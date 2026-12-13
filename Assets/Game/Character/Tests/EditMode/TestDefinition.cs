using Game.Character.Data;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>Blittable, padding-free test row (12 bytes).</summary>
    public struct TestRow
    {
        public int Value;
        public float Scale;
        public int OtherId;
    }

    /// <summary>Minimal ID-ed definition for registry / bake tests (kind = Test). Not used by content.</summary>
    public sealed class TestDefinition : IdentifiedDefinition<TestRow>
    {
        public int Value;
        public float Scale = 1f;
        public TestDefinition Other;

        public override DefinitionKind Kind => DefinitionKind.Test;

        protected override TestRow BakeRow() => new TestRow
        {
            Value = Value,
            Scale = Scale,
            OtherId = Other != null ? Other.StableId : 0,
        };

        public static TestDefinition Create(int id, int value, float scale = 1f, string name = null)
        {
            var d = ScriptableObject.CreateInstance<TestDefinition>();
            d.name = name ?? $"Test{id}";
            d.SetStableId(id);
            d.Value = value;
            d.Scale = scale;
            return d;
        }
    }
}
