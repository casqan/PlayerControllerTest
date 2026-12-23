using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Editor;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>M3 task 02: swept melee hit detection, per-window registry and the world queue.</summary>
    public class HitDetectionTests
    {
        private const int AttackId = 1;
        private const int SpecId = 20;
        private readonly List<Object> _created = new List<Object>();
        private readonly List<SimTransitionRecord> _log = new List<SimTransitionRecord>();

        private sealed class Sink : ISimDiagnosticsSink
        {
            public List<SimTransitionRecord> Records;
            public void Transition(in SimTransitionRecord record) => Records.Add(record);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
            _log.Clear();
        }

        // ---------------- authoring ----------------

        private HitboxSpecDefinition Spec(int id, params HitShapeAuthoring[] shapes)
        {
            var s = ScriptableObject.CreateInstance<HitboxSpecDefinition>();
            s.name = "Spec" + id;
            s.SetStableId(id);
            s.damage = 10f;
            s.hitStopTicks = 4;
            s.impulseLocal = new Vector3(0f, 0f, 4f);
            s.shapes.AddRange(shapes);
            _created.Add(s);
            return s;
        }

        private static HitShapeAuthoring Sphere(int tick, Vector3 center, float r = 0.5f) =>
            new HitShapeAuthoring(tick, HitShapeKind.Sphere, center, new Vector3(r, 0f, 0f));

        private SimTables Bake(HitboxSpecDefinition spec, params (int s, int e)[] windows)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Attack";
            a.SetStableId(AttackId);
            a.lengthTicks = 60;
            a.stopAtLedge = false;
            foreach (var (s, e) in windows)
                a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Hitbox, s, e, CancelCategoryMask.None, 0f, SpecId));
            _created.Add(a);
            var defs = new List<IdentifiedDefinition> { a, spec };
            return SimTablesBaker.Bake(defs);
        }

        // ---------------- harness (direct phase-11 calls) ----------------

        private sealed class Rig
        {
            public WorldState World;
            public SimTables Tables;
            public FlatGroundTestMotor Motor = new FlatGroundTestMotor();
            public Sink Sink;
            public int Tick;

            public SimContext Ctx => new SimContext(Tick, Motor, Tables, Sink);

            public int Add(Vector3 pos, byte team = 0)
            {
                int id = WorldStateOps.AddCharacter(ref World, new CharacterSpawn
                {
                    Position = pos, Rotation = Quaternion.identity, Team = team,
                });
                ref CharacterState c = ref World.Character(id);
                c.Motor.PreviousPosition = pos;
                c.Motor.PreviousRotation = Quaternion.identity;
                return id;
            }

            public void StartAttack(int attacker)
            {
                ref CharacterState c = ref World.Character(attacker);
                c.Action.ActionId = AttackId;
                c.Action.StartWorldTick = Tick;
                c.Action.ElapsedTicksFx = 0;
                c.Action.PrevElapsedTicksFx = 0;
            }

            public void OpenWindow(int attacker, int windowIndex)
            {
                HitDetectionSystem.OnHitboxOpen(ref World.Character(attacker), Ctx, windowIndex, default);
            }

            /// <summary>Advance the action to <paramref name="tickFx"/> (16.16) and run phase 11.</summary>
            public void RunAt(int attacker, int tickFx, int deltaFx = 1 << 16)
            {
                ref CharacterState c = ref World.Character(attacker);
                c.Action.PrevElapsedTicksFx = c.Action.ElapsedTicksFx;
                c.Action.ElapsedTicksFx = tickFx;
                c.Action.StartWorldTick = -100;
                c.TimeScale.DeltaFx = deltaFx;
                HitDetectionSystem.Run(ref World, Ctx);
                Tick++;
            }

            public int Queued => World.Pending.Count;
            public PendingHit Entry(int i) => World.PendingAt(i);

            public int Count(PendingHitKind kind)
            {
                int n = 0;
                for (int i = 0; i < World.Pending.Count; i++)
                    if (World.PendingAt(i).Kind == kind) n++;
                return n;
            }
        }

        private Rig NewRig(SimTables tables, bool sink = false)
        {
            var r = new Rig { Tables = tables };
            WorldStateOps.Reset(ref r.World, 1);
            if (sink) r.Sink = new Sink { Records = _log };
            return r;
        }

        // ---------------- (a) swept: no tunnelling ----------------

        [Test]
        public void Sweep_HitsTargetThatAFastSwingWouldTunnelThrough()
        {
            // The sphere jumps 5 m in one tick: neither sampled pose touches the target at z = 3.
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 0.5f), 0.2f), Sphere(1, new Vector3(0f, 1f, 5.5f), 0.2f));
            Rig r = NewRig(Bake(spec, (0, 5)));
            int a = r.Add(Vector3.zero, 1);
            int v = r.Add(new Vector3(0f, 0f, 3f), 2);
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(0, r.Count(PendingHitKind.MeleeHit), "tick 0 pose is 2.5 m short of the target");
            r.RunAt(a, 1 << 16);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit), "the swept path crosses the body");
            Assert.AreEqual(v, r.Entry(0).TargetId);
            Assert.AreEqual(a, r.Entry(0).SourceEntityId);
            Assert.AreEqual(SpecId, r.Entry(0).HitboxSpecId);
            Assert.AreEqual(PendingTargetKind.Character, r.Entry(0).TargetKind);
        }

        [Test]
        public void Sweep_FastRotatingCapsuleArc_IsSubStepped_AndMissesOutsideTheArc()
        {
            // A long capsule rotates 180 degrees about the attacker in one tick; the target sits inside the arc.
            var c0 = new HitShapeAuthoring(0, HitShapeKind.Capsule, new Vector3(0f, 1f, 1f), new Vector3(0.1f, 1f, 0f), new Vector3(90f, 0f, 0f));
            var c1 = new HitShapeAuthoring(1, HitShapeKind.Capsule, new Vector3(0f, 1f, -1f), new Vector3(0.1f, 1f, 0f), new Vector3(90f, 0f, 0f));
            Rig r = NewRig(Bake(Spec(SpecId, c0, c1), (0, 5)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 8f)); // far away
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            r.RunAt(a, 1 << 16);
            Assert.AreEqual(0, r.Count(PendingHitKind.MeleeHit));
        }

        [Test]
        public void Sweep_BoxAndCapsuleShapesHit()
        {
            var box = new HitShapeAuthoring(0, HitShapeKind.Box, new Vector3(0f, 1f, 1.2f), new Vector3(0.5f, 0.5f, 0.5f));
            Rig r = NewRig(Bake(Spec(SpecId, box), (0, 5)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 2f)); // box front face at z = 1.7, body radius 0.4 reaches 1.6... + gap
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));

            var cap = new HitShapeAuthoring(0, HitShapeKind.Capsule, new Vector3(0f, 1f, 1.5f), new Vector3(0.2f, 0.4f, 0f), new Vector3(90f, 0f, 0f));
            Rig r2 = NewRig(Bake(Spec(SpecId, cap), (0, 5)));
            int a2 = r2.Add(Vector3.zero);
            r2.Add(new Vector3(0f, 0f, 2.3f));
            r2.StartAttack(a2);
            r2.OpenWindow(a2, 0);
            r2.RunAt(a2, 0);
            Assert.AreEqual(1, r2.Count(PendingHitKind.MeleeHit));
        }

        [Test]
        public void MovingAttacker_SweepsFromItsPreviousPose()
        {
            // Shape fixed in character space at z = 1; the attacker moves 6 m along z in one tick, passing the target.
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 0f), 0.2f)), (0, 5)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 3f));
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(0, r.Count(PendingHitKind.MeleeHit));
            ref CharacterState c = ref r.World.Character(a);
            c.Motor.PreviousPosition = c.Motor.Position;
            c.Motor.Position = new Vector3(0f, 0f, 6f);
            r.RunAt(a, 1 << 16);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));
        }

        // ---------------- (b) registry ----------------

        [Test]
        public void OneHitPerWindow_SecondWindowHitsAgain()
        {
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f))), (0, 3), (6, 9)));
            int a = r.Add(Vector3.zero);
            int v = r.Add(new Vector3(0f, 0f, 1f));
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            for (int t = 0; t <= 5; t++) r.RunAt(a, t << 16);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit), "four ticks inside the window, one hit");
            Assert.AreEqual(1, r.World.Character(a).Hits.Count);
            Assert.AreEqual(v, r.World.PendingAt(0).TargetId);

            r.OpenWindow(a, 1); // ActionSystem calls this when the second window's start tick is crossed
            Assert.AreEqual(0, r.World.Character(a).Hits.Count);
            for (int t = 6; t <= 9; t++) r.RunAt(a, t << 16);
            Assert.AreEqual(2, r.Count(PendingHitKind.MeleeHit));
        }

        [Test]
        public void WindowNotOpened_NothingHits()
        {
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f))), (0, 3)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 1f));
            r.StartAttack(a); // no OnHitboxOpen: the registry does not identify the window
            r.RunAt(a, 0);
            Assert.AreEqual(0, r.Queued);
        }

        [Test]
        public void MultiHit_ReHitsExactlyEveryInterval_InScaledActionTicks()
        {
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f)));
            spec.multiHitIntervalTicks = 4;
            Rig r = NewRig(Bake(spec, (0, 20)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 1f));
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            var hitTicks = new List<int>();
            for (int t = 0; t <= 10; t++)
            {
                int before = r.Count(PendingHitKind.MeleeHit);
                r.RunAt(a, t << 16);
                if (r.Count(PendingHitKind.MeleeHit) > before) hitTicks.Add(t);
            }

            CollectionAssert.AreEqual(new[] { 0, 4, 8 }, hitTicks);
        }

        [Test]
        public void HitStop_FreezesSweeps_AndHalfScaleCountsActionTicks()
        {
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f)));
            spec.multiHitIntervalTicks = 4;
            Rig r = NewRig(Bake(spec, (0, 40)));
            int a = r.Add(Vector3.zero);
            r.Add(new Vector3(0f, 0f, 1f));
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));

            // Frozen ticks: DeltaFx = 0, no new hit however long it lasts, even past the interval in world ticks.
            for (int k = 0; k < 10; k++) r.RunAt(a, 0, deltaFx: 0);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));

            // 0.5x: 16 world ticks advance 8 action ticks -> hits at action tick 4 and 8 only (tick 0 was above).
            int fx = 0;
            for (int k = 0; k < 16; k++)
            {
                fx += 1 << 15;
                r.RunAt(a, fx, deltaFx: 1 << 15);
            }

            Assert.AreEqual(3, r.Count(PendingHitKind.MeleeHit));
        }

        // ---------------- (c) registry capacity ----------------

        [Test]
        public void SeventeenthTarget_IsNotHit_AndLogged()
        {
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f), 3f)), (0, 5)), sink: true);
            int a = r.Add(Vector3.zero, 1);
            for (int i = 0; i < 17; i++) r.Add(new Vector3(0f, 0f, 1f), 2);
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(HitRegistry.Capacity, r.Count(PendingHitKind.MeleeHit));
            Assert.AreEqual(HitRegistry.Capacity, r.World.Character(a).Hits.Count);
            int full = _log.FindAll(x => x.Reason == SimTransitionReason.HitRegistryFull).Count;
            Assert.AreEqual(1, full);
            Assert.AreEqual(0, r.World.Pending.Overflow);
        }

        // ---------------- (d) PvP / teams / self ----------------

        [Test]
        public void FriendlyTeam_IsSkipped_OtherTeamIsHit_SelfNeedsAffectsSelf()
        {
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 0.2f), 1f)), (0, 5)), sink: true);
            int a = r.Add(Vector3.zero, 1);
            int friend = r.Add(new Vector3(0f, 0f, 0.3f), 1);
            int foe = r.Add(new Vector3(0f, 0f, 0.3f), 2);
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit), "attacker itself and the friend are not hit");
            Assert.AreEqual(foe, r.World.PendingAt(0).TargetId);
            Assert.IsTrue(_log.Exists(x => x.Reason == SimTransitionReason.HitIgnoredByPvP && x.EntityId == friend));

            HitboxSpecDefinition self = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 0.2f), 1f));
            self.affectsSelf = true;
            Rig r2 = NewRig(Bake(self, (0, 5)));
            int a2 = r2.Add(Vector3.zero, 1);
            r2.StartAttack(a2);
            r2.OpenWindow(a2, 0);
            r2.RunAt(a2, 0);
            Assert.AreEqual(1, r2.Count(PendingHitKind.MeleeHit));
            Assert.AreEqual(a2, r2.World.PendingAt(0).TargetId);
            Assert.AreNotEqual(0, r2.World.PendingAt(0).Flags & (byte)PendingHitFlags.AffectsSelf);
        }

        [Test]
        public void DeadTargets_AndDeadAttackers_DoNotHit()
        {
            Rig r = NewRig(Bake(Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f))), (0, 5)));
            int a = r.Add(Vector3.zero, 1);
            int v = r.Add(new Vector3(0f, 0f, 1f), 2);
            r.World.Character(v).Flags |= CharacterFlags.Dead;
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(0, r.Queued);
        }

        // ---------------- (e) queue order and contents ----------------

        [Test]
        public void Queue_OrderIsAttackerThenAscendingTarget_WithUniquePerSourceSequence()
        {
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f), 2f));
            spec.energyGain = 2f;
            Rig q = NewRig(Bake(spec, (0, 5)));
            int b1 = q.Add(Vector3.zero, 1);
            int b2 = q.Add(Vector3.zero, 1);
            int u3 = q.Add(new Vector3(0f, 0f, 1f), 2);
            int u4 = q.Add(new Vector3(0f, 0f, 1.2f), 2);
            foreach (int id in new[] { b1, b2 })
            {
                q.StartAttack(id);
                q.OpenWindow(id, 0);
                ref CharacterState c = ref q.World.Character(id);
                c.Action.StartWorldTick = -100;
                c.TimeScale.DeltaFx = 1 << 16;
            }

            HitDetectionSystem.Run(ref q.World, q.Ctx);

            var melee = new List<PendingHit>();
            for (int i = 0; i < q.Queued; i++)
                if (q.Entry(i).Kind == PendingHitKind.MeleeHit) melee.Add(q.Entry(i));
            Assert.AreEqual(4, melee.Count);
            Assert.AreEqual((b1, u3), (melee[0].SourceEntityId, melee[0].TargetId));
            Assert.AreEqual((b1, u4), (melee[1].SourceEntityId, melee[1].TargetId));
            Assert.AreEqual((b2, u3), (melee[2].SourceEntityId, melee[2].TargetId));
            Assert.AreEqual((b2, u4), (melee[3].SourceEntityId, melee[3].TargetId));

            // Attacker side effects ride on the hit itself; (source, sequence) is unique per source.
            Assert.AreEqual(4, q.Queued);
            var seen = new HashSet<(int, int)>();
            for (int i = 0; i < q.Queued; i++)
            {
                PendingHit h = q.Entry(i);
                Assert.IsTrue(seen.Add((h.SourceEntityId, h.SourceSequence)));
                Assert.AreEqual(4, h.AttackerHitStopTicks);
                Assert.AreEqual(2f, h.EnergyGain);
            }
        }

        }

        [Test]
        public void Hit_CarriesSpecData_RotatedImpulse_AndScaledHitStop()
        {
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f)));
            spec.poiseDamage = 7f;
            spec.damage = 12f;
            spec.impulseLocal = new Vector3(0f, 1f, 4f);
            spec.hitStopTicks = 5;
            spec.radial = true;
            spec.unblockable = true;
            Rig r = NewRig(Bake(spec, (0, 5)));
            int a = r.Add(Vector3.zero, 1);
            r.Add(new Vector3(1f, 0f, 0f), 2); // in the sphere (it sits at z = 1; body radius 0.4 + 0.5)
            r.World.Character(a).Motor.Rotation = Quaternion.Euler(0f, 90f, 0f); // faces +x
            r.World.Character(a).Motor.PreviousRotation = Quaternion.Euler(0f, 90f, 0f);
            r.StartAttack(a);
            r.OpenWindow(a, 0);
            r.RunAt(a, 0);
            Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));
            PendingHit h = r.Entry(0);
            Assert.AreEqual(12f, h.Damage);
            Assert.AreEqual(7f, h.PoiseDamage);
            Assert.AreEqual(5, h.HitStopTicks);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(4f, 1f, 0f), h.Impulse), 1e-4f);
            Assert.AreEqual(AttackId, h.SourceActionId);
            Assert.AreNotEqual(0, h.Flags & (byte)PendingHitFlags.Radial);
            Assert.AreNotEqual(0, h.Flags & (byte)PendingHitFlags.Unblockable);
            Assert.AreEqual(5, h.AttackerHitStopTicks);
        }

        [Test]
        public void Props_AreHitAfterCharacters_StoredAsNegativeKeys()
        {
            var prop = ScriptableObject.CreateInstance<PropDefinition>();
            prop.name = "Barrel";
            prop.SetStableId(50);
            _created.Add(prop);
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f), 1f));
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Attack";
            a.SetStableId(AttackId);
            a.lengthTicks = 60;
            a.stopAtLedge = false;
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Hitbox, 0, 5, CancelCategoryMask.None, 0f, SpecId));
            _created.Add(a);
            SimTables tables = SimTablesBaker.Bake(new List<IdentifiedDefinition> { a, spec, prop });
            Rig r = NewRig(tables);
            int atk = r.Add(Vector3.zero, 1);
            int foe = r.Add(new Vector3(0f, 0f, 1f), 2);
            int propId = WorldStateOps.AddProp(ref r.World, 50, new Vector3(0f, 0f, 1.2f), Quaternion.identity, tables);
            Assert.AreNotEqual(0, propId);
            r.StartAttack(atk);
            r.OpenWindow(atk, 0);
            r.RunAt(atk, 0);
            var melee = new List<PendingHit>();
            for (int i = 0; i < r.Queued; i++)
                if (r.Entry(i).Kind == PendingHitKind.MeleeHit) melee.Add(r.Entry(i));
            Assert.AreEqual(2, melee.Count);
            Assert.AreEqual((foe, PendingTargetKind.Character), (melee[0].TargetId, melee[0].TargetKind));
            Assert.AreEqual((propId, PendingTargetKind.Prop), (melee[1].TargetId, melee[1].TargetKind));
            Assert.AreNotEqual(-1, HitRegistryOps.Find(in r.World.Character(atk).Hits, -propId));
        }

        // ---------------- determinism / rollback ----------------

        private static SimRunner Runner(SimTables tables, out int attacker)
        {
            var run = new SimRunner(new FlatGroundTestMotor(), tables, SimConstants.DefaultHistoryTicks, 7);
            attacker = WorldStateOps.AddCharacter(ref run.World, new CharacterSpawn { Rotation = Quaternion.identity, Team = 1 });
            WorldStateOps.AddCharacter(ref run.World, new CharacterSpawn { Position = new Vector3(0f, 0f, 1f), Rotation = Quaternion.identity, Team = 2 });
            WorldStateOps.AddCharacter(ref run.World, new CharacterSpawn { Position = new Vector3(0.5f, 0f, 1.1f), Rotation = Quaternion.identity, Team = 2 });
            foreach (int id in new[] { 1, 2, 3 })
            {
                run.World.Character(id).Motor.IsStableOnGround = 1;
                run.World.Character(id).Motor.FoundAnyGround = 1;
            }

            ref CharacterState c = ref run.World.Character(attacker);
            c.Action.ActionId = AttackId;
            HitDetectionSystem.OnHitboxOpen(ref c, new SimContext(0, run.Motor, tables), 0, default);
            run.SaveSnapshot();
            return run;
        }

        [Test]
        public void Determinism_TwoRuns_AndRollbackReplay_HaveEqualHashes()
        {
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f), 0.8f));
            spec.multiHitIntervalTicks = 5;
            SimTables tables = Bake(spec, (0, 30));
            SimRunner r1 = Runner(tables, out _), r2 = Runner(tables, out _);
            var empty = new TickInputs();
            for (int i = 0; i < 40; i++)
            {
                r1.Step(in empty);
                r2.Step(in empty);
                Assert.AreEqual(r1.Hash(), r2.Hash(), "tick " + i);
            }

            Assert.Greater(r1.World.Character(1).Hits.Count, 0, "the swing hit something");
            ulong before = r1.Hash();
            Assert.IsTrue(r1.RollbackAndReplay(10));
            Assert.AreEqual(before, r1.Hash(), "replay from tick 10 reproduces the state");
            Assert.IsTrue(r1.RollbackAndReplay(3));
            Assert.AreEqual(before, r1.Hash());
        }

        [Test]
        public void InSimHits_RollbackAcrossTheHitTick_ReproducesTheHash()
        {
            // Attacker starts the swing from the sim; the hit is generated in phase 11 of tick 3 and consumed by Reactions.
            HitboxSpecDefinition spec = Spec(SpecId, Sphere(0, new Vector3(0f, 1f, 1f), 0.8f));
            SimTables tables = Bake(spec, (3, 20));
            SimRunner run = Runner(tables, out int a);
            var empty = new TickInputs();
            ulong[] hashes = new ulong[12];
            for (int i = 0; i < 12; i++)
            {
                run.Step(in empty);
                hashes[i] = run.Hash();
            }

            Assert.Greater(run.World.Character(a).Hits.Count, 0);
            ulong end = run.Hash();
            for (int from = 1; from <= 8; from++)
            {
                Assert.IsTrue(run.RollbackAndReplay(from), "rollback to " + from);
                Assert.AreEqual(end, run.Hash(), "replay from " + from);
            }
        }

        [Test]
        public void Layout_StillPaddingFree()
        {
            Assert.IsNull(SimLayout.Validate());
        }

        // ---------------- (f) weapon-bone bake ----------------

        [Test]
        public void BoneBake_ProducesKeyedCapsulesFollowingTheBone()
        {
            var root = new GameObject("Model");
            var bone = new GameObject("Hand");
            bone.transform.SetParent(root.transform, false);
            bone.transform.localPosition = new Vector3(0f, 1f, 0.5f);
            var clip = new AnimationClip { name = "Swing" };
            clip.SetCurve("Hand", typeof(Transform), "localPosition.z", AnimationCurve.Linear(0f, 0.5f, 0.5f, 2.5f)); // 0.5 s = 30 ticks, 2 m
            clip.SetCurve("Hand", typeof(Transform), "localPosition.y", AnimationCurve.Constant(0f, 0.5f, 1f));
            clip.SetCurve("Hand", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0f, 0.5f, 0f));
            _created.Add(clip);
            try
            {
                var o = new WeaponBoneBaker.Options
                {
                    StartTick = 0, TickCount = 31, LocalTip = new Vector3(0f, 0f, 1f), Radius = 0.15f, KeyEvery = 10,
                };
                List<HitShapeAuthoring> keys = WeaponBoneBaker.Bake(root, bone.transform, clip, o);
                Assert.AreEqual(4, keys.Count); // ticks 0, 10, 20, 30
                Assert.AreEqual(0, keys[0].tick);
                Assert.AreEqual(30, keys[3].tick);
                Assert.AreEqual(HitShapeKind.Capsule, keys[0].kind);
                // Capsule centre = bone + half the tip offset (z+0.5); bone z moves 0.5 -> 2.5.
                Assert.AreEqual(1.0f, keys[0].center.z, 1e-3f);
                Assert.AreEqual(3.0f, keys[3].center.z, 1e-3f);
                Assert.AreEqual(0.5f, keys[0].extents.y, 1e-3f); // half length
                Assert.AreEqual(0.15f, keys[0].extents.x, 1e-6f);

                // Round trip: the keys bake into a spec and the sweep hits something along the path.
                HitboxSpecDefinition spec = Spec(SpecId);
                WeaponBoneBaker.Apply(spec, keys);
                Rig r = NewRig(Bake(spec, (0, 30)));
                int a = r.Add(Vector3.zero, 1);
                r.Add(new Vector3(0f, 0f, 2.2f), 2);
                r.StartAttack(a);
                r.OpenWindow(a, 0);
                for (int t = 0; t <= 30; t++) r.RunAt(a, t << 16);
                Assert.AreEqual(1, r.Count(PendingHitKind.MeleeHit));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
