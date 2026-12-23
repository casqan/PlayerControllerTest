using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>M3 task 05: soft separation between characters (Design/03).</summary>
    public class SoftSeparationTests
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

        private static int Spawn(ref WorldState w, Vector3 pos, byte massClass)
        {
            int id = WorldStateOps.AddCharacter(ref w, new CharacterSpawn
            {
                Position = pos, Rotation = Quaternion.identity, MassClass = massClass, Team = (byte)(1 + massClass),
            });
            return id;
        }

        private static WorldState[] NewWorld()
        {
            var w = new WorldState[1];
            WorldStateOps.Reset(ref w[0]);
            return w;
        }

        private static SimContext Ctx(SimTables t = null) => new SimContext(0, new FlatGroundTestMotor(), t);

        private static float Depth => SimTuning.Default.Combat.MaxSeparationPerTick;

        [Test]
        public void SameClass_Overlap_PushesSymmetricAlongCentreLine_AndIsCapped()
        {
            var w = NewWorld();
            int a = Spawn(ref w[0], new Vector3(0f, 0f, 0f), 0);
            int b = Spawn(ref w[0], new Vector3(0.5f, 0f, 0f), 0);
            SoftSeparationSystem.Run(ref w[0], Ctx());
            Vector3 pa = w[0].Character(a).Motor.SeparationPush, pb = w[0].Character(b).Motor.SeparationPush;
            Assert.AreEqual(-Depth * 0.5f, pa.x, 1e-6f);
            Assert.AreEqual(+Depth * 0.5f, pb.x, 1e-6f);
            Assert.AreEqual(0f, pa.y);
            Assert.AreEqual(0f, pa.z, 1e-6f);
            Assert.AreEqual(0f, (pa + pb).magnitude, 1e-6f, "equal weights push equally and oppositely");
        }

        [Test]
        public void SmallOverlap_IsNotCapped_AndMovesBothOutToContact()
        {
            var w = NewWorld();
            float r2 = 2f * SimTuning.Default.Combat.BodyCapsuleRadius;
            int a = Spawn(ref w[0], Vector3.zero, 0);
            int b = Spawn(ref w[0], new Vector3(0f, 0f, r2 - 0.02f), 0);
            SoftSeparationSystem.Run(ref w[0], Ctx());
            Assert.AreEqual(-0.01f, w[0].Character(a).Motor.SeparationPush.z, 1e-5f);
            Assert.AreEqual(+0.01f, w[0].Character(b).Motor.SeparationPush.z, 1e-5f);
        }

        [Test]
        public void MassClass_WeightsTheSplit_HeavierMovesLess()
        {
            var w = NewWorld();
            CombatTuning t = SimTuning.Default.Combat;
            int light = Spawn(ref w[0], Vector3.zero, 0);
            int boss = Spawn(ref w[0], new Vector3(0.4f, 0f, 0f), 3);
            SoftSeparationSystem.Run(ref w[0], Ctx());
            float wl = t.MassWeight(0), wb = t.MassWeight(3);
            Assert.AreEqual(-Depth * wl / (wl + wb), w[0].Character(light).Motor.SeparationPush.x, 1e-6f);
            Assert.AreEqual(+Depth * wb / (wl + wb), w[0].Character(boss).Motor.SeparationPush.x, 1e-6f);
            Assert.Greater(Mathf.Abs(w[0].Character(light).Motor.SeparationPush.x), Mathf.Abs(w[0].Character(boss).Motor.SeparationPush.x));
        }

        [Test]
        public void Result_IsOrderIndependent_SwappingIdsGivesTheSamePerClassPush()
        {
            var w1 = NewWorld();
            int l1 = Spawn(ref w1[0], Vector3.zero, 0);
            int h1 = Spawn(ref w1[0], new Vector3(0.5f, 0f, 0f), 2);
            var w2 = NewWorld();
            int h2 = Spawn(ref w2[0], new Vector3(0.5f, 0f, 0f), 2);
            int l2 = Spawn(ref w2[0], Vector3.zero, 0);
            SoftSeparationSystem.Run(ref w1[0], Ctx());
            SoftSeparationSystem.Run(ref w2[0], Ctx());
            Assert.AreEqual(w1[0].Character(l1).Motor.SeparationPush.x, w2[0].Character(l2).Motor.SeparationPush.x, 1e-6f);
            Assert.AreEqual(w1[0].Character(h1).Motor.SeparationPush.x, w2[0].Character(h2).Motor.SeparationPush.x, 1e-6f);
        }

        [Test]
        public void ThreeCharacters_AccumulatePerPair_InIdOrder()
        {
            var w = NewWorld();
            int a = Spawn(ref w[0], new Vector3(-0.5f, 0f, 0f), 0);
            int b = Spawn(ref w[0], Vector3.zero, 0);
            int c = Spawn(ref w[0], new Vector3(0.5f, 0f, 0f), 0);
            SoftSeparationSystem.Run(ref w[0], Ctx());
            // b is pushed by a (+x) and by c (-x): cancels. a and c are only pushed outwards.
            Assert.AreEqual(0f, w[0].Character(b).Motor.SeparationPush.x, 1e-6f);
            Assert.Less(w[0].Character(a).Motor.SeparationPush.x, 0f);
            Assert.Greater(w[0].Character(c).Motor.SeparationPush.x, 0f);
        }

        [Test]
        public void NoOverlap_OrVerticallyApart_OrDead_NoPush()
        {
            var w = NewWorld();
            int a = Spawn(ref w[0], Vector3.zero, 0);
            int far = Spawn(ref w[0], new Vector3(2f, 0f, 0f), 0);
            int above = Spawn(ref w[0], new Vector3(0.1f, 5f, 0f), 0);
            int dead = Spawn(ref w[0], new Vector3(0.1f, 0f, 0.1f), 0);
            w[0].Character(dead).Flags |= CharacterFlags.Dead;
            SoftSeparationSystem.Run(ref w[0], Ctx());
            for (int id = 1; id <= 4; id++)
                Assert.AreEqual(Vector3.zero, w[0].Character(id).Motor.SeparationPush, "id " + id);
            _ = a; _ = far; _ = above;
        }

        [Test]
        public void ExactlyStacked_PushesDeterministically()
        {
            var w = NewWorld();
            int a = Spawn(ref w[0], Vector3.zero, 0);
            int b = Spawn(ref w[0], Vector3.zero, 0);
            SoftSeparationSystem.Run(ref w[0], Ctx());
            Assert.Less(w[0].Character(a).Motor.SeparationPush.x, 0f);
            Assert.Greater(w[0].Character(b).Motor.SeparationPush.x, 0f);
        }

        [Test]
        public void AirborneForcedReaction_IsSkipped()
        {
            var launch = ScriptableObject.CreateInstance<ActionDefinition>();
            launch.name = "Launch";
            launch.SetStableId(7);
            launch.lengthTicks = 30;
            launch.forcedReaction = true;
            launch.ungrounded = true;
            _created.Add(launch);
            SimTables tables = SimTablesBaker.Bake(new List<IdentifiedDefinition> { launch });

            var w = NewWorld();
            int a = Spawn(ref w[0], Vector3.zero, 0);
            int b = Spawn(ref w[0], new Vector3(0.3f, 0f, 0f), 0);
            w[0].Character(b).Action.ActionId = 7;
            SoftSeparationSystem.Run(ref w[0], Ctx(tables));
            Assert.AreEqual(Vector3.zero, w[0].Character(a).Motor.SeparationPush);
            Assert.AreEqual(Vector3.zero, w[0].Character(b).Motor.SeparationPush);
        }

        [Test]
        public void Push_IsAppliedThroughTheMotor_AndClampedByStaticWorld()
        {
            // A stands at a wall; B presses against A from the open side. The push on A points into the wall, so the
            // motor step (static clamp) must keep A at the wall while B is moved back.
            var motor = new FlatGroundTestMotor { WallX = 5f };
            var runner = new SimRunner(motor, seed: 1);
            int b = Spawn(ref runner.World, new Vector3(4.7f, 0f, 0f), 0);
            int a = Spawn(ref runner.World, new Vector3(5f, 0f, 0f), 0);
            runner.SaveSnapshot();
            var inputs = new TickInputs();
            for (int i = 0; i < 40; i++) runner.Step(in inputs);

            Vector3 pa = runner.World.Character(a).Motor.Position, pb = runner.World.Character(b).Motor.Position;
            Assert.LessOrEqual(pa.x, 5f + 1e-4f, "separation must not push A through the wall");
            Assert.Less(pb.x, 4.7f, "B is pushed away from A");
            Assert.AreEqual(0.8f, pa.x - pb.x, 0.05f, "pair ends up roughly in contact");
        }

        [Test]
        public void Separation_IsDeterministic_AndRollbackSafe()
        {
            var runner = new SimRunner(new FlatGroundTestMotor(), seed: 3);
            Spawn(ref runner.World, Vector3.zero, 0);
            Spawn(ref runner.World, new Vector3(0.3f, 0f, 0f), 2);
            Spawn(ref runner.World, new Vector3(0.1f, 0f, 0.2f), 3);
            runner.SaveSnapshot();
            var inputs = new TickInputs();
            for (int i = 0; i < 30; i++) runner.Step(in inputs);
            ulong h = runner.Hash();
            Assert.IsTrue(runner.RollbackAndReplay(10));
            Assert.AreEqual(h, runner.Hash());
        }
    }
}
