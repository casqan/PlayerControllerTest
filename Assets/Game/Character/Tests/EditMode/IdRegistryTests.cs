using System;
using System.Collections.Generic;
using System.Linq;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    public class IdRegistryTests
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

        private TestDefinition Def(int id, int value, float scale = 1f, string name = null)
        {
            TestDefinition d = TestDefinition.Create(id, value, scale, name);
            _created.Add(d);
            return d;
        }

        private static List<RegistryIssueType> Types(IEnumerable<RegistryIssue> issues) => issues.Select(i => i.Type).ToList();

        // ---------------- Registry: assignment ----------------

        [Test]
        public void Register_AllocatesSequentialIds_AndIsIdempotent()
        {
            var r = new IdRegistryData();
            int a = r.Register("guid-a", DefinitionKind.Action, null);
            int b = r.Register("guid-b", DefinitionKind.Moveset, null);
            Assert.AreEqual(1, a);
            Assert.AreEqual(2, b);
            Assert.AreEqual(a, r.Register("guid-a", DefinitionKind.Action, null));
            Assert.AreEqual(3, r.NextId);
        }

        [Test]
        public void Retire_NeverReusesId()
        {
            var r = new IdRegistryData();
            r.Register("guid-a", DefinitionKind.Action, null);
            int b = r.Register("guid-b", DefinitionKind.Action, null);
            Assert.AreEqual(b, r.Retire("guid-b"));
            Assert.IsTrue(r.IsRetired(b));

            int c = r.Register("guid-c", DefinitionKind.Action, null);
            Assert.AreNotEqual(b, c);
            // Even if an asset still carries the retired id, it is not adopted.
            int d = r.Register("guid-d", DefinitionKind.Action, null, authoredId: b);
            Assert.AreNotEqual(b, d);
            // Re-registering the deleted asset's GUID (e.g. restored from VCS) also gets a fresh id.
            Assert.AreNotEqual(b, r.Register("guid-b", DefinitionKind.Action, null));
        }

        [Test]
        public void Register_AdoptsFreeAuthoredId_ButReassignsDuplicatedAsset()
        {
            var r = new IdRegistryData();
            Assert.AreEqual(50, r.Register("guid-a", DefinitionKind.Skill, null, authoredId: 50));
            Assert.AreEqual(51, r.NextId, "counter stays ahead of adopted ids");
            // A copy of asset A (Ctrl+D) carries id 50 but has a new GUID -> fresh id.
            int copy = r.Register("guid-copy", DefinitionKind.Skill, null, authoredId: 50);
            Assert.AreEqual(51, copy);
        }

        // ---------------- Registry: validation ----------------

        [Test]
        public void Validate_CleanRegistry_HasNoIssues()
        {
            var r = new IdRegistryData();
            TestDefinition a = Def(0, 1), b = Def(0, 2);
            a.SetStableId(r.Register("ga", a.Kind, a));
            b.SetStableId(r.Register("gb", b.Kind, b));
            var live = new[]
            {
                new LiveDefinition("ga", a.StableId, a.Kind, "a"),
                new LiveDefinition("gb", b.StableId, b.Kind, "b"),
            };
            CollectionAssert.IsEmpty(r.Validate(live));
        }

        [Test]
        public void Validate_DetectsDuplicateId()
        {
            var r = new IdRegistryData();
            TestDefinition a = Def(0, 1);
            a.SetStableId(r.Register("ga", a.Kind, a));
            var live = new[]
            {
                new LiveDefinition("ga", a.StableId, DefinitionKind.Test, "a"),
                new LiveDefinition("ga-copy", a.StableId, DefinitionKind.Test, "a copy"),
            };
            List<RegistryIssue> issues = r.Validate(live);
            CollectionAssert.Contains(Types(issues), RegistryIssueType.DuplicateId);
            CollectionAssert.Contains(Types(issues), RegistryIssueType.Unregistered);
        }

        [Test]
        public void Validate_DetectsRetiredIdReuse()
        {
            var r = new IdRegistryData();
            TestDefinition a = Def(0, 1);
            int id = r.Register("ga", a.Kind, a);
            r.Retire("ga");
            var live = new[] { new LiveDefinition("gx", id, DefinitionKind.Test, "x") };
            List<RegistryIssue> issues = r.Validate(live);
            CollectionAssert.Contains(Types(issues), RegistryIssueType.RetiredIdInUse);
        }

        [Test]
        public void Validate_DetectsMissingId_Mismatch_KindMismatch_AndOrphans()
        {
            var r = new IdRegistryData();
            TestDefinition a = Def(0, 1), b = Def(0, 2), gone = Def(0, 3);
            r.Register("ga", DefinitionKind.Test, a);
            r.Register("gb", DefinitionKind.Action, b);
            r.Register("ggone", DefinitionKind.Test, gone);
            var live = new[]
            {
                new LiveDefinition("ga", 99, DefinitionKind.Test, "a"), // id mismatch
                new LiveDefinition("gb", 2, DefinitionKind.Test, "b"), // kind mismatch
                new LiveDefinition("gnew", 0, DefinitionKind.Test, "new"), // missing id
            };
            List<RegistryIssueType> types = Types(r.Validate(live));
            CollectionAssert.Contains(types, RegistryIssueType.IdMismatch);
            CollectionAssert.Contains(types, RegistryIssueType.KindMismatch);
            CollectionAssert.Contains(types, RegistryIssueType.MissingId);
            CollectionAssert.Contains(types, RegistryIssueType.OrphanEntry);
        }

        // ---------------- Bake + content hash ----------------

        [Test]
        public void Bake_SameInput_SameHash_RegardlessOfOrder()
        {
            TestDefinition a = Def(10, 1), b = Def(3, 2, 0.5f), c = Def(7, 3);
            b.Other = a;
            SimTables t1 = SimTablesBaker.Bake(new[] { a, b, c });
            SimTables t2 = SimTablesBaker.Bake(new[] { c, a, b });
            Assert.AreEqual(t1.ContentHash, t2.ContentHash);
            Assert.AreNotEqual(SimTables.Empty.ContentHash, t1.ContentHash);
        }

        [Test]
        public void Bake_AnyContentChange_ChangesHash()
        {
            TestDefinition a = Def(10, 1), b = Def(3, 2);
            ulong h0 = SimTablesBaker.Bake(new[] { a, b }).ContentHash;

            a.Value = 5;
            ulong hValue = SimTablesBaker.Bake(new[] { a, b }).ContentHash;
            a.Value = 1;
            Assert.AreEqual(h0, SimTablesBaker.Bake(new[] { a, b }).ContentHash, "reverting restores the hash");

            b.SetStableId(4);
            ulong hId = SimTablesBaker.Bake(new[] { a, b }).ContentHash;
            b.SetStableId(3);

            b.Other = a;
            ulong hRef = SimTablesBaker.Bake(new[] { a, b }).ContentHash;
            b.Other = null;

            ulong hAdded = SimTablesBaker.Bake(new[] { a, b, Def(11, 0) }).ContentHash;

            var all = new HashSet<ulong> { h0, hValue, hId, hRef, hAdded };
            Assert.AreEqual(5, all.Count);
        }

        [Test]
        public void Bake_ProducesSortedLookupTable()
        {
            TestDefinition a = Def(10, 100), b = Def(3, 30, 0.5f);
            b.Other = a;
            SimTables tables = SimTablesBaker.Bake(new[] { a, b });

            BakedTable<TestRow> table = tables.Table<TestRow>(DefinitionKind.Test);
            Assert.AreEqual(2, table.Count);
            Assert.AreEqual(3, table.IdAt(0));
            Assert.AreEqual(10, table.IdAt(1));
            Assert.AreEqual(30, table.Get(3).Value);
            Assert.AreEqual(0.5f, table.Get(3).Scale);
            Assert.AreEqual(10, table.Get(3).OtherId);
            Assert.IsFalse(table.TryGet(4, out _));
            Assert.Throws<KeyNotFoundException>(() => table.Get(4));
            Assert.IsNull(tables.Table<TestRow>(DefinitionKind.Action));
            Assert.Throws<InvalidCastException>(() => tables.Table<int>(DefinitionKind.Test));
            Assert.IsTrue(tables.TryGetKind(10, out DefinitionKind kind));
            Assert.AreEqual(DefinitionKind.Test, kind);
        }

        [Test]
        public void Bake_RejectsDuplicateOrMissingIds()
        {
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new[] { Def(5, 1), Def(5, 2) }));
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new[] { Def(0, 1) }));
        }

        [Test]
        public void Bake_FromRegistry_MatchesDirectBake()
        {
            var registry = ScriptableObject.CreateInstance<DefinitionRegistry>();
            _created.Add(registry);
            TestDefinition a = Def(0, 1), b = Def(0, 2);
            a.SetStableId(registry.Data.Register("ga", a.Kind, a));
            b.SetStableId(registry.Data.Register("gb", b.Kind, b));

            Assert.AreEqual(SimTablesBaker.Bake(new[] { a, b }).ContentHash, SimTablesBaker.Bake(registry).ContentHash);

            a.SetStableId(77); // asset drifted from the registry
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(registry));
        }

        [Test]
        public void BakedTable_RejectsPaddedRowTypes()
        {
            Assert.Throws<ArgumentException>(() =>
                new BakedTable<PaddedRow>(DefinitionKind.Test, new[] { 1 }, new[] { new PaddedRow() }));
        }

        [Test]
        public void SimContext_ExposesTables()
        {
            SimTables tables = SimTablesBaker.Bake(new[] { Def(1, 1) });
            var ctx = new SimContext(0, new FlatGroundTestMotor(), tables);
            Assert.AreSame(tables, ctx.Tables);
            Assert.AreSame(SimTables.Empty, new SimContext(0, new FlatGroundTestMotor(), null).Tables);
        }

        private struct PaddedRow
        {
            public byte A;
            public int B;
        }
    }
}
