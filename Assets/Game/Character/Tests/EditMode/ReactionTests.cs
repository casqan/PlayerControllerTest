using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>
    /// M3 task 03: reactions, poise, Forced actions, impulses, wall / ground impacts and hit-stop. Hits are enqueued
    /// straight into the world queue (as hit detection does) and the Reactions phase is observed.
    /// </summary>
    public class ReactionTests
    {
        // Action ids.
        private const int Stagger = 1, Knockback = 2, LaunchAct = 3, Knockdown = 4, Death = 5, Armored = 6, Invuln = 7, Dodge = 8;
        private const int SpecKnockback = 20, MovesetId = 10, PlayerArch = 40, DummyArch = 41, Set = 30;

        private readonly List<Object> _created = new List<Object>();
        private readonly List<SimEvent> _events = new List<SimEvent>();
        private FlatGroundTestMotor _motor;
        private SimRunner _r;

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
            _events.Clear();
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

        private ActionDefinition Act(int id, int len, ActionTier tier, bool reaction, bool ungrounded = false,
            params ActionWindowAuthoring[] windows)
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
            float value = 0f) => new ActionWindowAuthoring(type, s, e, mask, value, 0);

        private SimTables Bake(bool wallBounce = true)
        {
            ActionDefinition stagger = Act(Stagger, 30, ActionTier.Forced, true);
            ActionDefinition knockback = Act(Knockback, 40, ActionTier.Forced, true);
            ActionDefinition launch = Act(LaunchAct, 200, ActionTier.Forced, true, true);
            ActionDefinition down = Act(Knockdown, 80, ActionTier.Forced, true, false,
                W(ActionWindowType.Invulnerable, 0, 19), W(ActionWindowType.Cancel, 20, 79, CancelCategoryMask.Evade));
            ActionDefinition death = Act(Death, 90, ActionTier.Forced, true);
            ActionDefinition armored = Act(Armored, 40, ActionTier.Basic, false, false, W(ActionWindowType.SuperArmor, 0, 39, value: 10f));
            ActionDefinition invuln = Act(Invuln, 40, ActionTier.Basic, false, false, W(ActionWindowType.Invulnerable, 0, 39));
            ActionDefinition dodge = Act(Dodge, 20, ActionTier.Evade, false);

            var spec = Make<HitboxSpecDefinition>(SpecKnockback, "SpecKb");
            spec.damage = 1f;
            spec.minReaction = ReactionTier.Knockback;
            spec.shapes.Add(new HitShapeAuthoring(0, HitShapeKind.Sphere, new Vector3(0f, 1f, 1f), new Vector3(0.5f, 0f, 0f)));

            var set = Make<ReactionSetDefinition>(Set, "Set");
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Stagger, forcedAction = stagger });
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Knockback, forcedAction = knockback });
            set.reactions.Add(new ReactionAuthoring
            {
                tier = ReactionTier.Launch, forcedAction = launch, gravityScale = 0.6f,
                onWall = wallBounce
                    ? new ImpactAuthoring { kind = ImpactKind.Reflect, coefficient = 0.5f, minSpeed = 1f }
                    : new ImpactAuthoring { kind = ImpactKind.Stop, minSpeed = 1f },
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
                a.maxHealth = 100f;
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
            moveset.actions.AddRange(new[] { dodge });
            moveset.entryTransitions.Add(new TransitionAuthoring { target = dodge, button = AuthoringButton.Dodge, intent = IntentType.Press });

            var defs = new List<IdentifiedDefinition>
            {
                stagger, knockback, launch, down, death, armored, invuln, dodge, spec, set, moveset,
                Arch(PlayerArch, ArchetypeFlagMask.PlayerControlled), Arch(DummyArch, ArchetypeFlagMask.Dummy),
            };
            return SimTablesBaker.Bake(defs);
        }

        /// <summary>Entity 1 = attacker (team 1), entity 2 (and 3) = victims (team 2), all grounded at x = 0, 3, 6.</summary>
        private SimRunner Rig(int attackerArch = PlayerArch, int victimArch = DummyArch, int victims = 1, float wallX = float.NaN,
            bool wallBounce = true)
        {
            _motor = new FlatGroundTestMotor();
            if (!float.IsNaN(wallX)) _motor.WallX = wallX;
            var r = new SimRunner(_motor, Bake(wallBounce), 256, 5);
            SimTables t = r.Tables;
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, Team = 1, ArchetypeId = attackerArch }, t);
            for (int i = 0; i < victims; i++)
                WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn
                {
                    Rotation = Quaternion.identity, Team = 2, ArchetypeId = victimArch, MovesetId = MovesetId,
                    Position = new Vector3(0f, 0f, 3f * (i + 1)),
                }, t);
            for (int id = 1; id <= victims + 1; id++)
            {
                r.World.Character(id).Motor.IsStableOnGround = 1;
                r.World.Character(id).Motor.FoundAnyGround = 1;
            }

            r.SaveSnapshot();
            _r = r;
            _events.Clear();
            return r;
        }

        private ref CharacterState A => ref _r.World.Character(1);
        private ref CharacterState V => ref _r.World.Character(2);

        private void Push(int target, Vector3 impulse, int source = 1, int seq = 0, float damage = 0f, float poise = 0f,
            int hitStop = 0, int attackerHitStop = 0, float energy = 0f, int specId = 0, int overrideId = 0,
            PendingHitKind kind = PendingHitKind.MeleeHit, PendingHitFlags flags = PendingHitFlags.None)
        {
            var h = new PendingHit
            {
                TargetId = target, SourceEntityId = source, SourceSequence = seq, SourceActionId = 99, Impulse = impulse,
                Damage = damage, PoiseDamage = poise, HitStopTicks = hitStop, AttackerHitStopTicks = attackerHitStop,
                EnergyGain = energy, HitboxSpecId = (ushort)specId, ReactionOverrideId = (ushort)overrideId, Kind = kind,
                Flags = (byte)flags,
            };
            Assert.IsTrue(WorldStateOps.PushPending(ref _r.World, in h));
        }

        private void Step(InputButton held = InputButton.None, int slot = 0)
        {
            var inputs = new TickInputs();
            inputs.AtSlot(slot).ButtonsHeld = (uint)held;
            _r.Step(in inputs);
            for (int k = 0; k < _r.World.Events.Count; k++) _events.Add(_r.World.Events.Get(k));
        }

        private void Steps(int n)
        {
            for (int k = 0; k < n; k++) Step();
        }

        private bool Has(SimEventType type, int entity = 0)
        {
            foreach (SimEvent e in _events)
                if (e.Type == type && (entity == 0 || e.EntityId == entity)) return true;
            return false;
        }

        private SimEvent First(SimEventType type, int entity = 0)
        {
            foreach (SimEvent e in _events)
                if (e.Type == type && (entity == 0 || e.EntityId == entity)) return e;
            Assert.Fail("No " + type + " event.");
            return default;
        }

        private ReactionTier LastTier(int entity)
        {
            ReactionTier t = ReactionTier.None;
            foreach (SimEvent e in _events)
                if (e.Type == SimEventType.HitLanded && e.EntityId == entity) t = SimEvents.HitLandedTier(in e);
            return t;
        }

        // ---------------- tiers ----------------

        [TestCase(2f, 0f, ReactionTier.Stagger, Stagger)]
        [TestCase(5f, 0f, ReactionTier.Knockback, Knockback)]
        [TestCase(10f, 0f, ReactionTier.Launch, LaunchAct)]
        [TestCase(2f, 1f, ReactionTier.Launch, LaunchAct)] // any upward impulse launches
        public void PoiseBreak_TierComesFromImpulseOverMass(float forward, float up, ReactionTier tier, int action)
        {
            Rig();
            Push(2, new Vector3(0f, up, forward), damage: 5f, poise: 50f);
            Step();
            Assert.AreEqual(tier, V.Reaction.Tier);
            Assert.AreEqual(action, V.Action.ActionId);
            Assert.AreEqual(tier, LastTier(2));
            Assert.IsTrue(Has(SimEventType.ReactionStarted, 2));
            Assert.IsTrue(Has(SimEventType.PoiseBroken, 2));
            Assert.AreEqual(95f, V.Resources.Health.Current, 1e-4f);
        }

        [Test]
        public void SpecMinReaction_IsAFloor()
        {
            Rig();
            Push(2, new Vector3(0f, 0f, 1f), poise: 50f, specId: SpecKnockback);
            Step();
            Assert.AreEqual(ReactionTier.Knockback, V.Reaction.Tier);
        }

        [Test]
        public void UnbrokenPoise_WithoutArmor_IsFlinch_NoAction()
        {
            Rig();
            Push(2, new Vector3(0f, 0f, 9f), damage: 5f, poise: 5f);
            Step();
            Assert.AreEqual(ReactionTier.Flinch, LastTier(2));
            Assert.AreEqual(0, V.Action.ActionId);
            Assert.AreEqual(ReactionTier.None, V.Reaction.Tier);
            Assert.AreEqual(15f, V.Poise.Current, 1e-4f);
            Assert.AreEqual(Vector3.zero, V.External.Planar, "flinch impulse scale is 0 by default");
            Assert.IsFalse(Has(SimEventType.ReactionStarted));
        }

        [Test]
        public void SuperArmor_AbsorbsALightHit_AndAScaledImpulseApplies()
        {
            Rig();
            StartAction(Armored);
            Push(2, new Vector3(0f, 0f, 4f), damage: 3f, poise: 15f); // 20 - 15 + 10 armor > 0
            Step();
            Assert.AreEqual(ReactionTier.None, LastTier(2));
            Assert.AreEqual(Armored, V.Action.ActionId, "not interrupted");
            Assert.AreEqual(97f, V.Resources.Health.Current, 1e-4f, "damage still applies");
            Assert.AreEqual(4f * 0.25f, V.External.Planar.magnitude, 0.1f, "impulse x SuperArmorImpulseScale");
        }

        [Test]
        public void SuperArmor_Broken_LetsTheReactionThrough()
        {
            Rig();
            StartAction(Armored);
            Push(2, new Vector3(0f, 0f, 4f), damage: 3f, poise: 40f); // 20 - 40 + 10 < 0
            Step();
            Assert.AreEqual(ReactionTier.Knockback, V.Reaction.Tier);
            Assert.AreEqual(Knockback, V.Action.ActionId);
        }

        [Test]
        public void Invulnerable_IgnoresEverything_AndGivesTheAttackerNothing()
        {
            Rig();
            StartAction(Invuln);
            Push(2, new Vector3(0f, 5f, 9f), damage: 50f, poise: 99f, hitStop: 6, attackerHitStop: 6, energy: 5f);
            Push(2, new Vector3(0f, 0f, 0f), seq: 1, kind: PendingHitKind.HitStopOnly, attackerHitStop: 6, energy: 5f);
            // The HitStopOnly entry targets the attacker and shares the hit's source + sequence.
            ref PendingHit eff = ref _r.World.PendingAt(1);
            eff.TargetId = 1;
            eff.SourceSequence = 0;
            Step();
            Assert.IsTrue(Has(SimEventType.HitBlockedByInvuln, 2));
            Assert.AreEqual(100f, V.Resources.Health.Current);
            Assert.AreEqual(20f, V.Poise.Current);
            Assert.AreEqual(Invuln, V.Action.ActionId);
            Assert.AreEqual(Vector3.zero, V.External.Planar);
            Assert.AreEqual(0, V.TimeScale.HitStopTicks);
            Assert.AreEqual(0, A.TimeScale.HitStopTicks, "no hit-stop on a blocked hit");
            Assert.AreEqual(0f, A.Resources.Energy.Current);
        }

        [Test]
        public void Death_IgnoresSuperArmor_ButRespectsInvulnerable()
        {
            Rig();
            StartAction(Armored);
            Push(2, new Vector3(0f, 0f, 1f), damage: 500f, poise: 1f);
            Step();
            Assert.AreEqual(ReactionTier.Death, V.Reaction.Tier);
            Assert.AreEqual(Death, V.Action.ActionId);
            Assert.IsTrue(V.HasFlag(CharacterFlags.Dead));
            Assert.IsTrue(Has(SimEventType.Died, 2));
            // A corpse cannot be hit again.
            _events.Clear();
            Push(2, new Vector3(0f, 0f, 1f), damage: 5f, poise: 50f);
            Step();
            Assert.IsFalse(Has(SimEventType.HitLanded, 2));

            Rig();
            StartAction(Invuln);
            Push(2, new Vector3(0f, 0f, 1f), damage: 500f, poise: 50f);
            Step();
            Assert.IsFalse(V.HasFlag(CharacterFlags.Dead));
            Assert.AreEqual(100f, V.Resources.Health.Current);
        }

        private void StartAction(int actionId)
        {
            var events = new SimEventBuffer();
            Assert.IsTrue(ActionSystem.StartForcedCore(ref V, new SimContext(0, _motor, _r.Tables), ref events, actionId, ActionStartKind.Forced));
            _r.SaveSnapshot();
        }

        // ---------------- launch, juggle, impacts ----------------

        [Test]
        public void Launch_SetsVerticalVelocityAndUngroundTicks_AndExternalDecays()
        {
            Rig();
            Push(2, new Vector3(0f, 9f, 6f), damage: 1f, poise: 50f);
            Step();
            Assert.AreEqual(LaunchAct, V.Action.ActionId);
            Assert.AreEqual(ReactionTier.Launch, V.Reaction.Tier);
            Assert.AreEqual(9f, V.Motor.VerticalVelocity, 1e-4f);
            Assert.AreEqual(_r.Tables.Tuning.Combat.UngroundTicksOnLaunch, V.Motor.UngroundTicks);
            Assert.AreEqual(6f, V.External.Planar.z, 1e-4f);
            float before = V.External.Planar.z;
            Steps(5);
            Assert.Less(V.External.Planar.z, before);
            Assert.Greater(V.Motor.Position.y, 0f);
            Assert.AreEqual(MovementModeId.Airborne, V.Movement.ModeId);
        }

        [Test]
        public void Juggle_SecondHitResetsVerticalVelocity_WithLowGravityScale()
        {
            Rig();
            Push(2, new Vector3(0f, 9f, 0f), damage: 1f, poise: 50f);
            Step();
            Steps(14);
            Assert.AreEqual(MovementModeId.Airborne, V.Movement.ModeId);
            Assert.Less(V.Motor.VerticalVelocity, 9f);
            Assert.AreEqual(0.6f, V.Movement.GravityScale, 1e-5f, "juggle gravity");
            Push(2, new Vector3(0f, 7f, 0f), seq: 1, damage: 1f, poise: 1f); // poise stays <= 0 during the reaction
            Step();
            Assert.AreEqual(ReactionTier.Launch, V.Reaction.Tier);
            Assert.AreEqual(7f, V.Motor.VerticalVelocity, 1e-4f);
            Assert.AreEqual(LaunchAct, V.Action.ActionId);
        }

        [Test]
        public void WallBounce_ReflectsTheExternalVelocity()
        {
            Rig(wallX: 1f);
            V.Motor.Position = new Vector3(0f, 0f, 0f);
            Push(2, new Vector3(10f, 6f, 0f), damage: 1f, poise: 50f);
            Step();
            bool hit = false;
            for (int i = 0; i < 40 && !hit; i++)
            {
                Step();
                hit = Has(SimEventType.WallImpact, 2);
            }

            Assert.IsTrue(hit, "wall impact event");
            SimEvent e = First(SimEventType.WallImpact, 2);
            Assert.AreEqual((int)ImpactKind.Reflect, e.Param1);
            Assert.Less(V.External.Planar.x, 0f, "reflected away from the wall");
            Assert.AreEqual(1f, V.Motor.Position.x, 1e-3f);
        }

        [Test]
        public void WallStop_ZeroesTheExternalVelocity()
        {
            Rig(wallX: 1f, wallBounce: false);
            Push(2, new Vector3(10f, 6f, 0f), damage: 1f, poise: 50f);
            Step();
            for (int i = 0; i < 40 && !Has(SimEventType.WallImpact, 2); i++) Step();
            Assert.IsTrue(Has(SimEventType.WallImpact, 2));
            Assert.AreEqual(Vector3.zero, V.External.Planar);
        }

        [Test]
        public void Knockdown_OnLanding_ThenGetUpWithDodgeOut()
        {
            Rig();
            Push(2, new Vector3(0f, 8f, 0f), damage: 1f, poise: 50f);
            Step();
            for (int i = 0; i < 120 && !Has(SimEventType.GroundImpact, 2); i++) Step();
            Assert.IsTrue(Has(SimEventType.GroundImpact, 2), "ground impact");
            Assert.AreEqual(Knockdown, V.Action.ActionId);
            Assert.AreEqual(ReactionTier.Knockdown, V.Reaction.Tier);

            // Invulnerable while getting up: hits are ignored.
            _events.Clear();
            Push(2, new Vector3(0f, 0f, 5f), damage: 20f, poise: 50f);
            Step();
            Assert.IsTrue(Has(SimEventType.HitBlockedByInvuln, 2));
            Assert.AreEqual(Knockdown, V.Action.ActionId);

            // The Cancel window (tick 20+) allows Evade only: dodge-out.
            Steps(20);
            Step(InputButton.Dodge, slot: 1);
            Step();
            Assert.AreEqual(Dodge, V.Action.ActionId, "dodged out of the knockdown");
            Step();
            Assert.IsTrue(Has(SimEventType.GotUp, 2));
            Assert.AreEqual(ReactionTier.None, V.Reaction.Tier);
            Assert.AreEqual(V.Poise.Max, V.Poise.Current, "poise refilled after the reaction");
        }

        [Test]
        public void Knockdown_BeforeTheCancelWindow_RejectsEvade()
        {
            Rig();
            Push(2, new Vector3(0f, 8f, 0f), damage: 1f, poise: 50f);
            Step();
            for (int i = 0; i < 120 && !Has(SimEventType.GroundImpact, 2); i++) Step();
            Step(InputButton.Dodge, slot: 1);
            Step();
            Assert.AreEqual(Knockdown, V.Action.ActionId);
        }

        // ---------------- hit-stop ----------------

        [Test]
        public void HitStop_FreezesAttackerAndPveVictim_AndAppliesTheImpulseWhenItEnds()
        {
            Rig();
            Push(2, new Vector3(0f, 0f, 5f), damage: 1f, poise: 50f, hitStop: 6, attackerHitStop: 6, energy: 5f);
            Step();
            Assert.AreEqual(6, A.TimeScale.HitStopTicks);
            Assert.AreEqual(6, V.TimeScale.HitStopTicks);
            Assert.AreEqual(Knockback, V.Action.ActionId, "the reaction starts immediately");
            Assert.AreEqual(1, V.Reaction.HasPendingImpulse, "impulse waits for the freeze to end");
            Assert.AreEqual(Vector3.zero, V.External.Planar);
            Assert.AreEqual(5f, A.Resources.Energy.Current, 1e-4f);
            Assert.IsTrue(Has(SimEventType.HitStopStarted, 2));
            Assert.IsTrue(Has(SimEventType.HitStopStarted, 1));

            Vector3 pos = V.Motor.Position;
            for (int i = 0; i < 6; i++)
            {
                Step();
                Assert.AreEqual(0, V.TimeScale.DeltaFx, "frozen tick " + i);
                Assert.AreEqual(0, V.Action.ElapsedTicksFx, "action time frozen");
                Assert.AreEqual(pos, V.Motor.Position, "no sliding");
            }

            Assert.AreEqual(1, V.Reaction.HasPendingImpulse, "still pending on the last frozen tick");
            Step();
            Assert.AreEqual(0, V.Reaction.HasPendingImpulse);
            Assert.Greater(V.TimeScale.DeltaFx, 0);
            Assert.Greater(V.External.Planar.z, 4f, "applied on the first unfrozen tick");
            Assert.AreNotEqual(pos, V.Motor.Position);
        }

        [Test]
        public void HitStop_OverlapTakesTheLongerRemaining_NoStacking()
        {
            Rig();
            Push(2, new Vector3(0f, 0f, 1f), damage: 1f, poise: 50f, hitStop: 6, attackerHitStop: 6);
            Step();
            Steps(2); // 4 left
            Assert.AreEqual(4, V.TimeScale.HitStopTicks);
            Push(2, new Vector3(0f, 0f, 1f), seq: 1, damage: 1f, poise: 50f, hitStop: 3, attackerHitStop: 3);
            Step();
            Assert.AreEqual(3, V.TimeScale.HitStopTicks, "4 minus this tick's decrement, the shorter new hit does not extend it");
            Push(2, new Vector3(0f, 0f, 1f), seq: 2, damage: 1f, poise: 50f, hitStop: 9, attackerHitStop: 9);
            Step();
            Assert.AreEqual(9, V.TimeScale.HitStopTicks);
            Assert.AreEqual(9, A.TimeScale.HitStopTicks);
        }

        [Test]
        public void HitStop_PvPVictimIsNotFrozen_OnlyACosmeticEvent()
        {
            Rig(attackerArch: PlayerArch, victimArch: PlayerArch);
            Push(2, new Vector3(0f, 0f, 5f), damage: 1f, poise: 50f, hitStop: 6, attackerHitStop: 6);
            Step();
            Assert.AreEqual(0, V.TimeScale.HitStopTicks);
            Assert.AreEqual(6, A.TimeScale.HitStopTicks);
            Assert.AreEqual(0, V.Reaction.HasPendingImpulse);
            Assert.Greater(V.External.Planar.z, 4f, "impulse applies at once");
            SimEvent e = First(SimEventType.HitStopStarted, 2);
            Assert.AreEqual(1, e.Param1, "cosmetic-only flag");
            Assert.AreEqual(6, e.Param0);
        }

        [Test]
        public void FriendlyTeam_IsDropped()
        {
            Rig();
            V.Team = 1;
            Push(2, new Vector3(0f, 0f, 5f), damage: 10f, poise: 50f);
            Step();
            Assert.AreEqual(100f, V.Resources.Health.Current);
            Assert.IsFalse(Has(SimEventType.HitLanded, 2));
        }

        // ---------------- queue order, determinism ----------------

        [Test]
        public void Queue_IsAppliedInTargetThenSourceThenSequenceOrder()
        {
            Rig(victims: 2);
            Push(3, new Vector3(0f, 0f, 1f), seq: 1, damage: 3f, poise: 1f);
            Push(2, new Vector3(0f, 0f, 1f), seq: 5, damage: 2f, poise: 1f);
            Push(2, new Vector3(0f, 0f, 1f), seq: 2, damage: 1f, poise: 1f);
            Step();
            var order = new List<(int entity, float damage)>();
            foreach (SimEvent e in _events)
                if (e.Type == SimEventType.HitLanded) order.Add((e.EntityId, e.ParamF0));
            CollectionAssert.AreEqual(new[] { (2, 1f), (2, 2f), (3, 3f) }, order);
            Assert.AreEqual(5, _r.World.Character(2).Reaction.LastHitSequence);
        }

        private SimRunner Scripted()
        {
            SimRunner r = Rig(victims: 2);
            for (int t = 0; t < 120; t++)
            {
                if (t == 5) Push(2, new Vector3(1f, 9f, 6f), damage: 4f, poise: 50f, hitStop: 4, attackerHitStop: 4, energy: 2f);
                if (t == 30) Push(2, new Vector3(0f, 6f, 0f), seq: 1, damage: 4f, poise: 5f);
                if (t == 50) Push(3, new Vector3(0f, 0f, 5f), seq: 2, damage: 4f, poise: 50f, hitStop: 8, attackerHitStop: 8);
                if (t == 52) Push(3, new Vector3(0f, 0f, 9f), seq: 3, damage: 80f, poise: 50f);
                if (t == 5 || t == 30 || t == 50 || t == 52) r.SaveSnapshot(); // the queue is part of the snapshot
                Step();
            }

            return r;
        }

        [Test]
        public void SameScript_TwiceGivesTheSameHash()
        {
            ulong a = Scripted().Hash();
            ulong b = Scripted().Hash();
            Assert.AreEqual(a, b);
        }

        [Test]
        public void RollbackAndReplay_ReproducesTheState()
        {
            SimRunner r = Scripted();
            ulong h = r.Hash();
            Assert.IsTrue(r.RollbackAndReplay(52), "the last hit was injected at tick 52");
            Assert.AreEqual(h, r.Hash());
            Assert.IsTrue(r.RollbackAndReplay(70));
            Assert.AreEqual(h, r.Hash());
        }

        [Test]
        public void Layout_StillPaddingFree()
        {
            Assert.IsNull(SimLayout.Validate());
        }
    }
}
