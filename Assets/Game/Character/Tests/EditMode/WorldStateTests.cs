using System;
using System.Text;
using Game.Character.Sim;
using NUnit.Framework;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Game.Character.Tests
{
    public unsafe class LayoutTests
    {
        [Test]
        public void StateLayout_IsPaddingFree_AndSizesMatchConstants()
        {
            string err = SimLayout.Validate();
            Assert.IsNull(err, err);
        }

        [Test]
        public void StateStructs_AreBlittableAndUnmanaged()
        {
            foreach (Type t in SimLayout.StateRoots)
            {
                Assert.IsTrue(UnsafeUtility.IsBlittable(t), $"{t.Name} is not blittable");
                Assert.IsTrue(UnsafeUtility.IsUnmanaged(t), $"{t.Name} is not unmanaged");
            }
        }

        private struct PaddedExample
        {
            public byte A;
            public int B;
        }

        private struct BoolExample
        {
            public bool A;
            public byte B, C, D;
        }

        [Test]
        public void LayoutCheck_DetectsPaddingAndBools()
        {
            Assert.IsNotNull(SimLayout.CheckType(typeof(PaddedExample)));
            Assert.IsNotNull(SimLayout.CheckType(typeof(BoolExample)));
            Assert.IsNull(SimLayout.CheckType(typeof(CharacterState)));
        }

        [Test]
        public void TickInput_Is20Bytes()
        {
            Assert.AreEqual(20, sizeof(TickInput));
        }

        [Test]
        public void CharacterState_FitsInStride()
        {
            Assert.LessOrEqual(sizeof(CharacterState), SimConstants.CharacterStride);
            TestContext.WriteLine(
                $"CharacterState={sizeof(CharacterState)} WorldState={sizeof(WorldState)} TickInputs={sizeof(TickInputs)}");
        }
    }

    public unsafe class StateHashTests
    {
        [Test]
        public void XxHash64_MatchesReferenceVectors()
        {
            Assert.AreEqual(0xEF46DB3751D8E999UL, StateHash.XxHash64(null, 0));
            byte[] abc = Encoding.ASCII.GetBytes("abc");
            fixed (byte* p = abc) Assert.AreEqual(0x44BC2CF5AD770999UL, StateHash.XxHash64(p, 3));
        }

        [Test]
        public void SameState_SameHash_MutationChangesHash()
        {
            var a = TestWorlds.NewWorld();
            var b = TestWorlds.NewWorld();
            TestWorlds.Populate(ref a[0]);
            TestWorlds.Populate(ref b[0]);
            Assert.AreEqual(StateHash.World(a[0]), StateHash.World(b[0]));

            b[0].Character(2).Poise.Current += 1f;
            Assert.AreNotEqual(StateHash.World(a[0]), StateHash.World(b[0]));
            b[0].Character(2).Poise.Current -= 1f;
            Assert.AreEqual(StateHash.World(a[0]), StateHash.World(b[0]));

            b[0].Character(3).Motor.MustUnground = 1;
            Assert.AreNotEqual(StateHash.World(a[0]), StateHash.World(b[0]));
        }

        [Test]
        public void GarbageMemory_DoesNotLeakIntoHash()
        {
            var clean = TestWorlds.NewWorld();
            var dirty = new WorldState[1];
            fixed (WorldState* p = &dirty[0]) UnsafeUtility.MemSet(p, 0xAB, sizeof(WorldState));

            TestWorlds.Populate(ref clean[0]);
            TestWorlds.Populate(ref dirty[0]); // Populate starts with Reset
            Assert.AreEqual(StateHash.World(clean[0]), StateHash.World(dirty[0]));
        }

        [Test]
        public void ReusedSlot_HashesLikeFreshSlot()
        {
            var a = TestWorlds.NewWorld();
            var b = TestWorlds.NewWorld();
            TestWorlds.Populate(ref a[0]);
            TestWorlds.Populate(ref b[0]);

            // Dirty slot 2 heavily, remove it and re-add with the same spawn.
            ref CharacterState c = ref b[0].Character(2);
            c.Hits.Count = 5;
            c.Resources.CooldownTicks[3] = 99;
            c.Status.StatusAt(4).Remaining = 77;
            Vector3 pos = c.Motor.Position;
            WorldStateOps.RemoveCharacter(ref b[0], 2);
            int id = WorldStateOps.AddCharacter(ref b[0], new CharacterSpawn { Position = pos, Team = 0 });
            Assert.AreEqual(2, id);

            ref CharacterState ca = ref a[0].Character(2);
            WorldStateOps.RemoveCharacter(ref a[0], 2);
            WorldStateOps.AddCharacter(ref a[0], new CharacterSpawn { Position = pos, Team = 0 });
            Assert.AreEqual(StateHash.World(a[0]), StateHash.World(b[0]));
            Assert.AreEqual(1, ca.Active);
        }

        [Test]
        public void PerCharacterHash_IdentifiesDivergingEntity()
        {
            var a = TestWorlds.NewWorld();
            var b = TestWorlds.NewWorld();
            TestWorlds.Populate(ref a[0]);
            TestWorlds.Populate(ref b[0]);
            b[0].Character(3).Motor.Position.x += 0.001f;
            Assert.AreEqual(StateHash.Character(a[0], 1), StateHash.Character(b[0], 1));
            Assert.AreNotEqual(StateHash.Character(a[0], 3), StateHash.Character(b[0], 3));
        }
    }

    public class RingBufferTests
    {
        [Test]
        public void SnapshotSaveRestore_RoundTrips()
        {
            var w = TestWorlds.NewWorld();
            TestWorlds.Populate(ref w[0]);
            ulong before = StateHash.World(w[0]);

            var ring = new TickRingBuffer<WorldState>(16);
            ring.Store(w[0].Tick, in w[0]);

            w[0].Character(1).Motor.Position = new Vector3(100, 5, 3);
            w[0].Tick = 999;
            Assert.AreNotEqual(before, StateHash.World(w[0]));

            Assert.IsTrue(ring.TryCopyTo(0, ref w[0]));
            Assert.AreEqual(before, StateHash.World(w[0]));
            Assert.AreEqual(before, StateHash.World(ring.Get(0)));
        }

        [Test]
        public void Ring_WrapsAndForgetsOldTicks()
        {
            var ring = new TickRingBuffer<int>(4);
            for (int t = 0; t < 10; t++) ring.Store(t, t * 10);

            Assert.AreEqual(9, ring.NewestTick);
            for (int t = 6; t <= 9; t++)
            {
                Assert.IsTrue(ring.Contains(t), $"tick {t}");
                Assert.AreEqual(t * 10, ring.Get(t));
            }

            for (int t = 0; t <= 5; t++) Assert.IsFalse(ring.Contains(t), $"tick {t}");
            Assert.IsFalse(ring.Contains(10));
            Assert.IsFalse(ring.Contains(-1));
            Assert.Throws<ArgumentException>(() =>
            {
                var _ = ring.Get(2);
            });

            int v = -1;
            Assert.IsFalse(ring.TryCopyTo(3, ref v));
            Assert.AreEqual(-1, v);
        }

        [Test]
        public void InputHistoryRing_StoresTickInputs()
        {
            var ring = new TickRingBuffer<TickInputs>(SimConstants.DefaultHistoryTicks);
            var inputs = new TickInputs();
            inputs.AtSlot(5).ButtonsHeld = (uint)InputButton.Jump;
            inputs.TryAddCommand(new SimCommand { EntityId = 6, Type = SimCommandType.Equip, Arg0 = 42 });
            ring.Store(70, in inputs);

            TickInputs back = default;
            Assert.IsTrue(ring.TryCopyTo(70, ref back));
            Assert.IsTrue(back.Get(5).IsHeld(InputButton.Jump));
            Assert.AreEqual(1, back.Commands.Count);
            Assert.AreEqual(42, back.GetCommand(0).Arg0);
            Assert.AreEqual(64, ring.Capacity);
        }
    }

    public class TickInputTests
    {
        [Test]
        public void Quantization_RoundTrips()
        {
            var i = new TickInput { Move = new Vector2(0.5f, -1f), CameraYawDegrees = 270f, CameraPitchDegrees = -30f };
            Assert.AreEqual(0.5f, i.Move.x, 1f / 127f);
            Assert.AreEqual(-1f, i.Move.y, 1e-6f);
            Assert.AreEqual(270f, i.CameraYawDegrees, 360f / 65536f);
            Assert.AreEqual(-30f, i.CameraPitchDegrees, 0.01f);

            Assert.AreEqual(0, TickInput.QuantizeYaw(360f));
            Assert.AreEqual(TickInput.QuantizeYaw(350f), TickInput.QuantizeYaw(-10f));
            Assert.AreEqual(127, TickInput.QuantizeAxis(5f));
            Assert.AreEqual(0, TickInput.QuantizeAxis(float.NaN));
        }

        [Test]
        public void ButtonBits_AreDistinct_AndFit17()
        {
            Assert.AreEqual(1u << 16, (uint)InputButton.SkillSlot7);
            var i = new TickInput();
            i.SetHeld(InputButton.Dodge, true);
            i.SetHeld(InputButton.SkillSlot3, true);
            Assert.IsTrue(i.IsHeld(InputButton.Dodge));
            Assert.IsFalse(i.IsHeld(InputButton.Jump));
            i.SetHeld(InputButton.Dodge, false);
            Assert.IsFalse(i.IsHeld(InputButton.Dodge));
            Assert.IsTrue(i.IsHeld(InputButton.SkillSlot3));
        }
    }

    public class WorldOpsTests
    {
        [Test]
        public void Projectiles_FreeListIsDeterministic()
        {
            var w = TestWorlds.NewWorld();
            for (int i = 0; i < ProjectileArray.Capacity; i++)
                Assert.AreEqual(i,
                    WorldStateOps.SpawnProjectile(ref w[0], 1, 7, Vector3.zero, Vector3.forward, ProjectileFlags.None));
            Assert.AreEqual(-1,
                WorldStateOps.SpawnProjectile(ref w[0], 1, 7, Vector3.zero, Vector3.forward, ProjectileFlags.None));
            Assert.AreEqual(ProjectileArray.Capacity, w[0].Projectiles.ActiveCount);

            WorldStateOps.DespawnProjectile(ref w[0], 5);
            WorldStateOps.DespawnProjectile(ref w[0], 9);
            Assert.AreEqual(9,
                WorldStateOps.SpawnProjectile(ref w[0], 2, 7, Vector3.zero, Vector3.zero, ProjectileFlags.Hitscan));
            int idx = WorldStateOps.SpawnProjectile(ref w[0], 2, 7, Vector3.zero, Vector3.zero, ProjectileFlags.None);
            Assert.AreEqual(5, idx);
            Assert.AreEqual((uint)ProjectileArray.Capacity + 2, w[0].ProjectileAt(idx).Id);
        }

        [Test]
        public void Characters_UseLowestFreeSlot_IdEqualsSlotPlusOne()
        {
            var w = TestWorlds.NewWorld();
            Assert.AreEqual(1, WorldStateOps.AddCharacter(ref w[0], default));
            Assert.AreEqual(2, WorldStateOps.AddCharacter(ref w[0], default));
            Assert.AreEqual(3, WorldStateOps.AddCharacter(ref w[0], default));
            WorldStateOps.RemoveCharacter(ref w[0], 2);
            Assert.IsFalse(w[0].IsCharacterActive(2));
            Assert.AreEqual(2, WorldStateOps.AddCharacter(ref w[0], default));
            Assert.AreEqual(3, w[0].CountCharacters());
            Assert.AreEqual(Quaternion.identity, w[0].Character(2).Motor.Rotation);
            Assert.AreEqual(Fixed16.One, w[0].Character(2).TimeScale.ScaleFx);
        }

        [Test]
        public void PendingQueue_PushAndOverflow()
        {
            var w = TestWorlds.NewWorld();
            for (int i = 0; i < PendingHitQueue.Capacity; i++)
                Assert.IsTrue(WorldStateOps.PushPending(ref w[0], new PendingHit { TargetId = 1, SourceSequence = i }));
            Assert.IsFalse(WorldStateOps.PushPending(ref w[0], new PendingHit()));
            Assert.AreEqual(1, w[0].Pending.Overflow);
            Assert.AreEqual(10, w[0].PendingAt(10).SourceSequence);
            WorldStateOps.ClearPending(ref w[0]);
            Assert.AreEqual(0, w[0].Pending.Count);
            Assert.AreEqual(StateHash.World(TestWorlds.NewWorld()[0]), StateHash.World(w[0]));
        }

        [Test]
        public void TimeScale_HalfSpeedAndHitStop()
        {
            var ts = new TimeScaleState { ScaleFx = Fixed16.FromFloat(0.5f) };
            int[] crossed = new int[4];
            for (int i = 0; i < 4; i++) crossed[i] = TimeScaleMath.Step(ref ts);
            CollectionAssert.AreEqual(new[] { 0, 1, 0, 1 }, crossed);

            ts = new TimeScaleState { ScaleFx = Fixed16.One, HitStopTicks = 2 };
            Assert.AreEqual(0, TimeScaleMath.Step(ref ts));
            Assert.AreEqual(0, TimeScaleMath.Step(ref ts));
            Assert.AreEqual(1, TimeScaleMath.Step(ref ts));
            Assert.AreEqual(0, ts.HitStopTicks);

            ts = new TimeScaleState { ScaleFx = Fixed16.FromFloat(10f) };
            Assert.AreEqual(2, TimeScaleMath.Step(ref ts)); // clamped to 2.0
        }
    }

    /// <summary>Helpers that keep large WorldState values on the heap.</summary>
    public static class TestWorlds
    {
        public static WorldState[] NewWorld(ulong seed = 0)
        {
            var w = new WorldState[1];
            WorldStateOps.Reset(ref w[0], seed);
            return w;
        }

        /// <summary>Reset + spawn a few characters with distinct, moving state.</summary>
        public static void Populate(ref WorldState w, int count = 4, ulong seed = 0)
        {
            WorldStateOps.Reset(ref w, seed);
            for (int i = 0; i < count; i++)
            {
                int id = WorldStateOps.AddCharacter(ref w, new CharacterSpawn
                {
                    Position = new Vector3(i * 2f, 1f + i, -i),
                    Rotation = Quaternion.Euler(0f, i * 45f, 0f),
                    Team = (byte)(i % 2),
                    MassClass = (byte)i,
                });
                ref CharacterState c = ref w.Character(id);
                c.Movement.LocomotionVelocity = new Vector3(1f + i, 0f, 0.5f * i);
                c.External.Planar = new Vector3(-0.25f * i, 0f, 0.1f);
                c.Poise.Current = c.Poise.Max = 50f + i;
                c.Resources.Health.Current = c.Resources.Health.Max = 100f;
                if (i == 2) c.TimeScale.ScaleFx = Fixed16.FromFloat(0.5f);
                if (i == 3) c.TimeScale.HitStopTicks = 5;
            }
        }
    }
}