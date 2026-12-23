using System.Collections.Generic;
using System.Linq;
using Game.Character.Data;
using Game.Character.Editor;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    public class ToolingValidationTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created) if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
        }

        private ActionDefinition Act(string n, int length = 20)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = n;
            a.lengthTicks = length;
            _created.Add(a);
            return a;
        }

        private MovesetDefinition Set(params ActionDefinition[] acts)
        {
            var m = ScriptableObject.CreateInstance<MovesetDefinition>();
            m.actions.AddRange(acts);
            _created.Add(m);
            return m;
        }

        private static TransitionAuthoring Tr(ActionDefinition target, AuthoringButton b = AuthoringButton.LightAttack, IntentType i = IntentType.Press)
            => new TransitionAuthoring { target = target, button = b, intent = i };

        private static int Count(List<ValidationIssue> l, string contains, ValidationSeverity? sev = null)
            => l.Count(x => x.Message.Contains(contains) && (sev == null || x.Severity == sev));

        [Test]
        public void MissingTarget_IsError()
        {
            var a = Act("A");
            var m = Set(a);
            m.entryTransitions.Add(Tr(null));
            Assert.AreEqual(1, Count(MovesetValidator.Validate(m), "no target", ValidationSeverity.Error));
        }

        [Test]
        public void TargetAndFromNotInList_Warn()
        {
            var a = Act("A"); var b = Act("B");
            var m = Set(a);
            m.entryTransitions.Add(Tr(b));
            m.actionTransitions.Add(new ActionTransitions { from = b, transitions = { Tr(a) } });
            var issues = MovesetValidator.Validate(m);
            Assert.AreEqual(1, Count(issues, "'from' action is not in"));
            Assert.GreaterOrEqual(Count(issues, "not in the moveset's action list"), 1);
        }

        [Test]
        public void Unreachable_Warns_Reachable_DoesNot()
        {
            var a = Act("A"); var b = Act("B"); var c = Act("C");
            var m = Set(a, b, c);
            m.entryTransitions.Add(Tr(a));
            m.actionTransitions.Add(new ActionTransitions { from = a, transitions = { Tr(b) } });
            var issues = MovesetValidator.Validate(m).Where(x => x.Message.Contains("unreachable")).ToList();
            Assert.AreEqual(1, issues.Count);
            StringAssert.Contains("'C'", issues[0].Location);
        }

        [Test]
        public void Shadowed_ByEarlierSuperset()
        {
            var a = Act("A"); var b = Act("B");
            var m = Set(a, b);
            m.entryTransitions.Add(Tr(a));                                     // matches any Press of Light
            m.entryTransitions.Add(new TransitionAuthoring { target = b, button = AuthoringButton.LightAttack, intent = IntentType.Tap,
                direction = TransitionDirection.Forward, ground = GroundCondition.Grounded, timingStart = 2, timingEnd = 5,
                heldButtons = AuthoringButtonMask.Dodge });
            Assert.AreEqual(1, Count(MovesetValidator.Validate(m), "Shadowed"));
        }

        [Test]
        public void NotShadowed_WhenEarlierIsMoreSpecific()
        {
            var a = Act("A"); var b = Act("B");
            var m = Set(a, b);
            m.entryTransitions.Add(new TransitionAuthoring { target = a, direction = TransitionDirection.Forward, timingStart = 3, timingEnd = 6 });
            m.entryTransitions.Add(Tr(b));
            Assert.AreEqual(0, Count(MovesetValidator.Validate(m), "Shadowed"));
            var t = m.entryTransitions[0];
            t.timingStart = -1; t.timingEnd = -1; t.direction = TransitionDirection.Any;
            t.requirementResource = ResourceKind.Stamina; t.requirementAmount = 10f;   // requirement => not a superset
            Assert.AreEqual(0, Count(MovesetValidator.Validate(m), "Shadowed"));
        }

        [Test]
        public void Duplicate_IsReported()
        {
            var a = Act("A");
            var m = Set(a);
            m.entryTransitions.Add(Tr(a));
            m.entryTransitions.Add(Tr(a));
            Assert.AreEqual(1, Count(MovesetValidator.Validate(m), "Duplicate of"));
            Assert.AreEqual(0, Count(MovesetValidator.Validate(m), "Shadowed"));
        }

        [Test]
        public void ActionWindows_Problems()
        {
            var a = Act("A", 10);
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Active, 5, 3));          // start > end
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Recovery, 8, 14));       // beyond length
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Startup, 0, 4));
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Startup, 3, 6));         // overlap
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Hitbox, 2, 2));          // too short
            a.windows.Add(new ActionWindowAuthoring(ActionWindowType.Event, 2, 2));           // fine
            a.motionKind = ActionMotionKind.CodeCurve;
            a.motionDistance = 0f;
            var issues = ActionValidator.Validate(a);
            Assert.AreEqual(1, Count(issues, "after end", ValidationSeverity.Error));
            Assert.AreEqual(1, Count(issues, "beyond action length"));
            Assert.AreEqual(1, Count(issues, "Overlaps"));
            Assert.AreEqual(1, Count(issues, "shorter than 2"));
            Assert.AreEqual(1, Count(issues, "zero distance"));
            Assert.AreEqual(1, Count(issues, "No animation clip", ValidationSeverity.Info));
        }

        [Test]
        public void RollRootMotion_MovesForward()
        {
            const string fbx = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Movement/HumanM@Roll01 [RM].fbx";
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));
            Assert.IsNotNull(clip, "roll clip not found");

            Assert.IsTrue(RootMotionBaker.TryBake(clip, out var f, out var r, out var y, out string err), err);
            Assert.AreEqual(Mathf.RoundToInt(clip.length * 60f) + 1, f.Length);
            Assert.AreEqual(0f, f[0], 1e-4f);
            Debug.Log($"Roll bake: forward {f[f.Length - 1]:0.00} m, right {r[r.Length - 1]:0.00} m, yaw {y[y.Length - 1]:0.0} deg over {f.Length} samples");
            Assert.Greater(f[f.Length - 1], 0.5f, "roll should travel forward > 0.5 m");

            const string tmp = "Assets/__ToolingTestTmp";
            AssetDatabase.CreateFolder("Assets", "__ToolingTestTmp");
            try
            {
                ActionMotionCurve asset = RootMotionBaker.BakeToAsset(clip, tmp);
                Assert.IsNotNull(asset);
                Assert.AreEqual(f.Length, asset.SampleCount);
                asset.Get(asset.SampleCount - 1, out float lf, out _, out _);
                Assert.AreEqual(f[f.Length - 1], lf, 1e-4f);
            }
            finally
            {
                AssetDatabase.DeleteAsset(tmp);
            }
        }
    }
}
