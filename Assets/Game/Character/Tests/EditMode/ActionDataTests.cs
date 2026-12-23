using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    public class ActionDataTests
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

        private ActionDefinition Action(int id, int length = 10, int windowEnd = 4)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Action" + id;
            a.SetStableId(id);
            a.lengthTicks = length;
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 3, windowEnd, CancelCategoryMask.Basic | CancelCategoryMask.Evade));
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Active, 1, 2));
            _created.Add(a);
            return a;
        }

        private MovesetDefinition Moveset(int id)
        {
            var m = ScriptableObject.CreateInstance<MovesetDefinition>();
            m.name = "Moveset" + id;
            m.SetStableId(id);
            _created.Add(m);
            return m;
        }

        private static TransitionAuthoring Tr(ActionDefinition target, AuthoringButton b = AuthoringButton.LightAttack) =>
            new TransitionAuthoring { target = target, button = b };

        private SimTables BakeSet(int windowEnd = 4, bool reverse = false)
        {
            ActionDefinition a1 = Action(1, 10, windowEnd), a2 = Action(2), a3 = Action(3);
            a1.motionKind = ActionMotionKind.CodeCurve;
            a1.motionDistance = 3f;
            MovesetDefinition m = Moveset(10);
            m.actions.AddRange(new[] { a1, a2, a3 });
            m.entryTransitions.Add(Tr(a1));
            m.entryTransitions.Add(Tr(a3, AuthoringButton.HeavyAttack));
            var l3 = new ActionTransitions { from = a3 };
            l3.transitions.Add(Tr(a1));
            var l1 = new ActionTransitions { from = a1 };
            l1.transitions.Add(Tr(a2));
            l1.transitions.Add(Tr(a3, AuthoringButton.HeavyAttack));
            if (reverse) { m.actionTransitions.Add(l1); m.actionTransitions.Add(l3); }
            else { m.actionTransitions.Add(l3); m.actionTransitions.Add(l1); }
            var defs = new List<IdentifiedDefinition> { a1, a2, a3, m };
            if (reverse) defs.Reverse();
            return SimTablesBaker.Bake(defs);
        }

        [Test]
        public void Bake_ProducesRowsPoolsAndAccessors()
        {
            SimTables t = BakeSet();
            Assert.IsTrue(t.TryGetAction(1, out ActionRow a1));
            Assert.IsFalse(t.TryGetAction(99, out _));
            Assert.AreEqual(10, a1.LengthTicks);
            Assert.AreEqual(11, a1.MotionCount);
            ReadOnlySpan<ActionWindowRow> w = t.Windows(a1);
            Assert.AreEqual(2, w.Length);
            Assert.AreEqual(ActionWindowType.Active, w[0].Type); // sorted by start
            Assert.AreEqual(ActionWindowType.Cancel, w[1].Type);
            Assert.AreEqual((ushort)(CancelCategory.Basic | CancelCategory.Evade), w[1].Mask);

            Assert.IsTrue(t.TryGetAction(2, out ActionRow a2));
            Assert.AreEqual(0, a2.MotionCount);
            Assert.AreEqual(0, t.Motion(a2).Length);

            Assert.IsTrue(t.TryGetMoveset(10, out MovesetRow m));
            Assert.IsFalse(t.TryGetMoveset(11, out _));
            Assert.AreEqual(2, t.EntryTransitions(m).Length);
            Assert.AreEqual(1, t.EntryTransitions(m)[0].TargetActionId);
            Assert.AreEqual((uint)InputButton.HeavyAttack, t.EntryTransitions(m)[1].Button);
        }

        [Test]
        public void CodeCurve_LinearThreeMetresOverTen_Sample5IsOnePointFive()
        {
            SimTables t = BakeSet();
            t.TryGetAction(1, out ActionRow a1);
            ReadOnlySpan<ActionMotionSample> s = t.Motion(a1);
            Assert.AreEqual(11, s.Length);
            Assert.AreEqual(0f, s[0].Forward, 1e-5f);
            Assert.AreEqual(1.5f, s[5].Forward, 1e-4f);
            Assert.AreEqual(3f, s[10].Forward, 1e-4f);
            Assert.AreEqual(0f, s[5].Right, 1e-5f);
        }

        [Test]
        public void TransitionsFor_ReturnsAuthoredOrder_AndEmptyForUnknown()
        {
            SimTables t = BakeSet();
            t.TryGetMoveset(10, out MovesetRow m);
            ReadOnlySpan<TransitionRow> l1 = t.TransitionsFor(m, 1);
            Assert.AreEqual(2, l1.Length);
            Assert.AreEqual(2, l1[0].TargetActionId);
            Assert.AreEqual(3, l1[1].TargetActionId);
            Assert.AreEqual(1, t.TransitionsFor(m, 3).Length);
            Assert.AreEqual(0, t.TransitionsFor(m, 2).Length);
            Assert.AreEqual(0, t.TransitionsFor(m, 77).Length);
            Assert.AreEqual(0, SimTables.Empty.EntryTransitions(default).Length);
            Assert.AreEqual(0, SimTables.Empty.TransitionsFor(default, 1).Length);
        }

        [Test]
        public void ContentHash_IdenticalAcrossBakes_AndChangesWithWindow()
        {
            ulong h1 = BakeSet().ContentHash;
            TearDown();
            ulong h2 = BakeSet(4, reverse: true).ContentHash;
            TearDown();
            ulong h3 = BakeSet(5).ContentHash;
            Assert.AreEqual(h1, h2);
            Assert.AreNotEqual(h1, h3);
        }

        [Test]
        public void Validate_BadSlice_Throws()
        {
            var actions = new BakedTable<ActionRow>(DefinitionKind.Action, new[] { 1 },
                new[] { new ActionRow { LengthTicks = 5, WindowStart = 0, WindowCount = 3 } });
            var defs = new[] { new DefinitionEntry(1, DefinitionKind.Action) };
            Assert.Throws<ArgumentException>(() => new SimTables(defs, new IBakedTable[] { actions }));

            var pool = new BakedPool<ActionWindowRow>(PoolKind.ActionWindows,
                new[] { new ActionWindowRow { Type = ActionWindowType.Active, Start = 0, End = 5 } });
            var actions2 = new BakedTable<ActionRow>(DefinitionKind.Action, new[] { 1 },
                new[] { new ActionRow { LengthTicks = 5, WindowStart = 0, WindowCount = 1 } });
            Assert.Throws<ArgumentException>(() =>
                new SimTables(defs, new IBakedTable[] { actions2 }, SimTuning.Default, new IBakedPool[] { pool })); // End >= Length

            var actions3 = new BakedTable<ActionRow>(DefinitionKind.Action, new[] { 1 },
                new[] { new ActionRow { LengthTicks = 5, MotionStart = 0, MotionCount = 3 } });
            Assert.Throws<ArgumentException>(() => new SimTables(defs, new IBakedTable[] { actions3 }));
        }

        [Test]
        public void Validate_MissingTransitionTarget_Throws()
        {
            var defs = new[] { new DefinitionEntry(1, DefinitionKind.Action), new DefinitionEntry(2, DefinitionKind.Moveset) };
            var actions = new BakedTable<ActionRow>(DefinitionKind.Action, new[] { 1 }, new[] { new ActionRow { LengthTicks = 5 } });
            var trans = new BakedPool<TransitionRow>(PoolKind.Transitions, new[]
            {
                new TransitionRow { TargetActionId = 42, Button = (uint)InputButton.LightAttack, Intent = IntentType.Press },
            });
            var ms = new BakedTable<MovesetRow>(DefinitionKind.Moveset, new[] { 2 },
                new[] { new MovesetRow { EntryStart = 0, EntryCount = 1 } });
            var ex = Assert.Throws<ArgumentException>(() => new SimTables(defs, new IBakedTable[] { actions, ms },
                SimTuning.Default, new IBakedPool[] { trans }));
            StringAssert.Contains("target 42", ex.Message);
        }

        [Test]
        public void Validate_BadButton_Throws()
        {
            var defs = new[] { new DefinitionEntry(1, DefinitionKind.Action), new DefinitionEntry(2, DefinitionKind.Moveset) };
            var actions = new BakedTable<ActionRow>(DefinitionKind.Action, new[] { 1 }, new[] { new ActionRow { LengthTicks = 5 } });
            var trans = new BakedPool<TransitionRow>(PoolKind.Transitions, new[]
            {
                new TransitionRow { TargetActionId = 1, Button = 3u, Intent = IntentType.Press },
            });
            var ms = new BakedTable<MovesetRow>(DefinitionKind.Moveset, new[] { 2 },
                new[] { new MovesetRow { EntryStart = 0, EntryCount = 1 } });
            Assert.Throws<ArgumentException>(() => new SimTables(defs, new IBakedTable[] { actions, ms },
                SimTuning.Default, new IBakedPool[] { trans }));
        }

        [Test]
        public void Bake_NullAndUnregisteredTargets_Throw()
        {
            ActionDefinition a = Action(1);
            ActionDefinition unregistered = Action(0);
            MovesetDefinition m = Moveset(10);
            m.entryTransitions.Add(new TransitionAuthoring { target = null });
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new IdentifiedDefinition[] { a, m }));

            m.entryTransitions.Clear();
            m.entryTransitions.Add(Tr(unregistered));
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new IdentifiedDefinition[] { a, m }));

            m.entryTransitions.Clear();
            m.actionTransitions.Add(new ActionTransitions { from = a });
            m.actionTransitions.Add(new ActionTransitions { from = a });
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new IdentifiedDefinition[] { a, m }));
        }

        [Test]
        public void SimLayout_AcceptsAllNewRowTypes()
        {
            foreach (Type ty in new[]
            {
                typeof(ActionRow), typeof(ActionWindowRow), typeof(ActionMotionSample), typeof(TransitionRow),
                typeof(MovesetRow), typeof(MovesetActionRow), typeof(ActionTuning), typeof(SimTuning),
            })
                Assert.IsNull(SimLayout.CheckType(ty), ty.Name);
        }

        [Test]
        public void SpawnMovesetId_IsWrittenToEquipment()
        {
            var world = new WorldState();
            WorldStateOps.Reset(ref world, 1);
            int id = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { MovesetId = 10 });
            Assert.AreEqual(10u, world.Character(id).Equipment.ComposedMovesetId);
        }
    }
}
