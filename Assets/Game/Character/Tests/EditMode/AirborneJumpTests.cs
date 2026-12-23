using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>Sword moveset content: an airborne Jump press must not start the Jump action (animation jitter).</summary>
    public class AirborneJumpTests
    {
        private const string RegistryPath = "Assets/Game/Content/DefinitionRegistry.asset";
        private const string TuningPath = "Assets/Game/Content/SimTuning.asset";
        private const string MovesetPath = "Assets/Game/Content/Actions/Sword_Moveset.asset";

        private SimRunner NewRunner(bool airborne)
        {
            var reg = AssetDatabase.LoadAssetAtPath<DefinitionRegistry>(RegistryPath);
            SimTables tables = SimTablesBaker.Bake(reg, AssetDatabase.LoadAssetAtPath<SimTuningAsset>(TuningPath));
            var moveset = AssetDatabase.LoadAssetAtPath<MovesetDefinition>(MovesetPath);
            var r = new SimRunner(new FlatGroundTestMotor(), tables, 256, 3);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn
            {
                Rotation = Quaternion.identity, MovesetId = moveset.StableId,
                Position = airborne ? new Vector3(0f, 50f, 0f) : Vector3.zero,
            });
            ref MotorState m = ref r.World.Character(1).Motor;
            m.IsStableOnGround = m.FoundAnyGround = (byte)(airborne ? 0 : 1);
            r.SaveSnapshot();
            return r;
        }

        private static TickInputs Press(bool down)
        {
            var inputs = new TickInputs();
            if (down) inputs.AtSlot(0).ButtonsHeld |= (uint)InputButton.Jump;
            return inputs;
        }

        private static int Run(SimRunner r, out bool everStartedAction)
        {
            everStartedAction = false;
            for (int t = 0; t < 12; t++)
            {
                r.Step(Press(t >= 2 && t < 5));
                if (r.World.Character(1).Action.ActionId != 0) everStartedAction = true;
            }
            return r.World.Character(1).Action.ActionId;
        }

        [Test]
        public void AirbornePress_DoesNotStartAnAction()
        {
            SimRunner r = NewRunner(true);
            Run(r, out bool started);
            Assert.IsFalse(started, "airborne Jump press started an action");
        }

        [Test]
        public void GroundedPress_StartsJumpAction()
        {
            SimRunner r = NewRunner(false);
            Run(r, out bool started);
            Assert.IsTrue(started, "grounded Jump press did not start the Jump action");
            Assert.Greater(r.World.Character(1).Motor.BaseVelocity.y + r.World.Character(1).Motor.Position.y, 0f);
        }

        [Test]
        public void SwordMoveset_PassesValidator_AndEntriesAreGroundOnly()
        {
            var moveset = AssetDatabase.LoadAssetAtPath<MovesetDefinition>(MovesetPath);
            foreach (ValidationIssue i in MovesetValidator.Validate(moveset))
                Assert.AreNotEqual(ValidationSeverity.Error, i.Severity, i.ToString());
            foreach (TransitionAuthoring t in moveset.entryTransitions)
                Assert.AreEqual(GroundCondition.Grounded, t.ground, t.target.name);
        }
    }
}
