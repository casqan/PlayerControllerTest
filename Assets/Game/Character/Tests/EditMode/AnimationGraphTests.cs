using Game.Character.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    public class AnimationGraphTests
    {
        private const float Dt = 1f / 60f;
        private GameObject _go;
        private CharacterAnimationGraph _graph;
        private ActionClipTable _table;
        private LocomotionClipSet _set;

        private static AnimationClip MakeClip(float length)
        {
            var c = new AnimationClip { legacy = false };
            c.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, 0f, length, 1f));
            return c;
        }

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("AnimTest");
            var animator = _go.AddComponent<Animator>();
            _set = ScriptableObject.CreateInstance<LocomotionClipSet>();
            _set.idle = new LocomotionClipSet.LoopClip { Clip = MakeClip(1f), ReferenceSpeed = 1f };
            _set.walk = new LocomotionClipSet.LoopClip { Clip = MakeClip(1f), ReferenceSpeed = 2f };
            _set.run = new LocomotionClipSet.LoopClip { Clip = MakeClip(1f), ReferenceSpeed = 5f };
            _set.sprint = new LocomotionClipSet.LoopClip { Clip = MakeClip(1f), ReferenceSpeed = 8f };
            _set.jumpRise = MakeClip(1f);
            _set.fall = MakeClip(1f);
            _table = ScriptableObject.CreateInstance<ActionClipTable>();
            _table.Entries.Add(new ActionClipTable.Entry { ActionId = 10, Clip = MakeClip(10f), Speed = 2f, BlendInTicks = 6 });
            _table.Entries.Add(new ActionClipTable.Entry { ActionId = 11, Clip = MakeClip(10f), Speed = 1f, BlendInTicks = 6 });
            _graph = new CharacterAnimationGraph(animator, _set);
        }

        [TearDown]
        public void TearDown()
        {
            _graph.Dispose();
            Object.DestroyImmediate(_go);
            Object.DestroyImmediate(_table);
            Object.DestroyImmediate(_set);
        }

        private AnimationFrame Frame(int action, int start, float elapsedTicks, float speed = 0f) => new AnimationFrame
        {
            PlanarSpeed = speed, Grounded = true, ActionId = action, ActionStartTick = start,
            ActionElapsedTicks = elapsedTicks, DeltaTime = Dt,
        };

        [Test]
        public void GraphBuildsAndEvaluatesLocomotion()
        {
            Assert.IsTrue(_graph.IsValid);
            for (int i = 0; i < 10; i++) _graph.Update(Frame(0, 0, 0f, 3f), _table);
            _graph.Update(new AnimationFrame { Grounded = false, VerticalVelocity = 4f, DeltaTime = Dt }, _table);
            Assert.AreEqual(0f, _graph.ActionLayerWeight);
        }

        [Test]
        public void ActionLayerFadesInAndOut()
        {
            _graph.Update(Frame(0, 0, 0f), _table);
            for (int i = 0; i < 6; i++) _graph.Update(Frame(10, 100, i, 0f), _table);
            Assert.AreEqual(1f, _graph.ActionLayerWeight, 1e-4f);
            _graph.Update(Frame(0, 0, 0f), _table); // action ended: fade out over its BlendInTicks
            for (int i = 0; i < 6; i++) _graph.Update(Frame(0, 0, 0f), _table);
            Assert.AreEqual(0f, _graph.ActionLayerWeight, 1e-4f);
        }

        [Test]
        public void ActionWithoutClip_KeepsActionLayerWeightZero()
        {
            _table.Entries.Add(new ActionClipTable.Entry { ActionId = 12, Clip = null, Speed = 1f, BlendInTicks = 4 });
            _graph.Update(Frame(0, 0, 0f), _table);
            for (int i = 0; i < 3; i++)
            {
                _graph.Update(Frame(12, 100, i), _table); // clipless action (Jump), and an id absent from the table
                Assert.AreEqual(0f, _graph.ActionLayerWeight, 1e-4f);
            }
            _graph.Update(Frame(99, 200, 0f), _table);
            Assert.AreEqual(0f, _graph.ActionLayerWeight, 1e-4f);
        }

        [Test]
        public void ClipTimeFollowsElapsedTicksTimesSpeed()
        {
            _graph.Update(Frame(10, 100, 0f), _table);
            _graph.Update(Frame(10, 100, 30f), _table);
            Assert.AreEqual(30f / 60f * 2f, _graph.CurrentActionClipTime, 1e-4f);
        }

        [Test]
        public void MispredictionCrossfadesOverFourFrames()
        {
            for (int i = 0; i < 10; i++) _graph.Update(Frame(10, 100, i), _table);
            Assert.AreEqual(1f, _graph.ActionLayerWeight, 1e-4f);
            _graph.NotifyReplayed();
            _graph.Update(Frame(11, 105, 4f), _table); // corrected action
            Assert.AreEqual(11, _graph.DisplayedActionId);
            Assert.AreEqual(0.25f, _graph.CrossfadeProgress, 1e-4f);
            Assert.AreEqual(4f / 60f, _graph.CurrentActionClipTime, 1e-4f, "corrected action time, no rewind");
            for (int i = 1; i < 3; i++) _graph.Update(Frame(11, 105, 4f + i), _table);
            Assert.Less(_graph.CrossfadeProgress, 1f);
            _graph.Update(Frame(11, 105, 7f), _table);
            Assert.AreEqual(1f, _graph.CrossfadeProgress, 1e-4f);
            Assert.IsFalse(_graph.HasPreviousClip);
        }
    }
}
