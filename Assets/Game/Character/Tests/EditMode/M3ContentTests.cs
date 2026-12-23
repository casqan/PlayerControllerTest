using System.Linq;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEditor;

namespace Game.Character.Tests
{
    /// <summary>M3 content: the registry bakes and every action / moveset validates without errors.</summary>
    public class M3ContentTests
    {
        [Test]
        public void Content_Bakes_AndValidatorsReportNoErrors()
        {
            var reg = AssetDatabase.LoadAssetAtPath<DefinitionRegistry>("Assets/Game/Content/DefinitionRegistry.asset");
            Assert.NotNull(reg);
            SimTables t = SimTablesBaker.Bake(reg, AssetDatabase.LoadAssetAtPath<SimTuningAsset>("Assets/Game/Content/SimTuning.asset"));
            Assert.NotNull(t);
            foreach (string guid in AssetDatabase.FindAssets("t:ActionDefinition", new[] { "Assets/Game/Content" }))
            {
                var a = AssetDatabase.LoadAssetAtPath<ActionDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                var errs = ActionValidator.Validate(a).Where(i => i.Severity == ValidationSeverity.Error).ToList();
                Assert.IsEmpty(errs, a.name);
            }
            var m = AssetDatabase.LoadAssetAtPath<MovesetDefinition>("Assets/Game/Content/Actions/Sword_Moveset.asset");
            Assert.IsEmpty(MovesetValidator.Validate(m).Where(i => i.Severity == ValidationSeverity.Error).ToList());
            Assert.IsTrue(t.TryGetArchetype(AssetDatabase.LoadAssetAtPath<CharacterArchetypeDefinition>("Assets/Game/Content/Combat/Archetypes/Archetype_Dummy.asset").StableId, out _));
            Assert.IsTrue(t.TryGetPropDef((ushort)AssetDatabase.LoadAssetAtPath<PropDefinition>("Assets/Game/Content/Combat/Props/Prop_ExplosiveBarrel.asset").StableId, out _));
        }
    }
}
