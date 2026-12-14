using System.Collections.Generic;
using Game.Character.Motor.KCC;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>
    /// KCC adapter against real PhysX scene queries (play mode: KCC's MonoBehaviours need Awake/OnEnable).
    /// Scene: a 100×1×100 static floor with its top at y = 0 and a wall whose near face is at z = 3.
    /// </summary>
    public class KccMotorTests
    {
        private const float Dt = SimConstants.FixedDt;
        private const float WallFaceZ = 3f;

        private readonly List<GameObject> _scene = new List<GameObject>();
        private KccCharacterMotor _motor;
        private KccMotorConfig _config;

        [SetUp]
        public void SetUp()
        {
            Assert.IsTrue(Application.isPlaying, "KCC tests must run in play mode");
            Assert.IsTrue(SimPhysicsLayers.AllDefined, "Sim physics layers missing from TagManager");

            int staticLayer = SimPhysicsLayers.StaticWorld;
            _scene.Add(Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(100f, 1f, 100f), staticLayer));
            _scene.Add(Box("Wall", new Vector3(0f, 1.5f, WallFaceZ + 0.5f), new Vector3(20f, 3f, 1f), staticLayer));
            // A dynamic (cosmetic) body right in the path: must be ignored.
            GameObject crate = Box("CosmeticCrate", new Vector3(0f, 0.5f, -3f), Vector3.one,
                SimPhysicsLayers.CosmeticProp);
            crate.AddComponent<Rigidbody>();
            _scene.Add(crate);
            KccCharacterMotor.SyncPhysics();

            _config = KccMotorConfig.CreateDefault();
            _motor = new KccCharacterMotor(_config);
        }

        [TearDown]
        public void TearDown()
        {
            _motor.Dispose();
            foreach (GameObject go in _scene) Object.DestroyImmediate(go);
            _scene.Clear();
            Object.DestroyImmediate(_config);
        }

        // ---------------- Tests ----------------

        [Test]
        public void FlatPlane_FallsGrounds_AndStaysGroundedWhileMoving()
        {
            MotorState s = Spawn(new Vector3(0f, 0.5f, 0f));
            for (int i = 0; i < 60; i++) Step(1, ref s, Vector3.zero, out _);

            Assert.IsTrue(s.IsGrounded, "should be grounded after falling 0.5 m");
            Assert.AreEqual(0f, s.Position.y, 0.02f);
            Assert.That(Vector3.Angle(s.GroundNormal, Vector3.up), Is.LessThan(0.1f));

            for (int i = 0; i < 120; i++)
            {
                Step(1, ref s, new Vector3(3f, 0f, 0f), out _);
                Assert.IsTrue(s.IsGrounded, $"lost ground at tick {i}");
                Assert.AreEqual(0f, s.Position.y, 0.02f);
            }

            Assert.AreEqual(6f, s.Position.x, 0.05f);
        }

        [Test]
        public void LandedHit_IsReportedOnce()
        {
            MotorState s = Spawn(new Vector3(0f, 1f, 0f));
            int landed = 0;
            for (int i = 0; i < 90; i++)
            {
                Step(1, ref s, Vector3.zero, out MotorHits hits);
                if (hits.Landed != 0)
                {
                    landed++;
                    Assert.Greater(hits.LandingSpeed, 1f);
                }
            }

            Assert.AreEqual(1, landed);
        }

        [Test]
        public void MovingIntoWall_IsBlocked_AndReportsWallHit()
        {
            MotorState s = Spawn(Vector3.zero);
            bool hitWall = false;
            Vector3 wallNormal = default;
            for (int i = 0; i < 120; i++)
            {
                Step(1, ref s, new Vector3(0f, 0f, 5f), out MotorHits hits);
                if (hits.HitWall != 0)
                {
                    hitWall = true;
                    wallNormal = hits.WallNormal;
                }
            }

            float expected = WallFaceZ - _config.CapsuleRadius;
            Assert.That(s.Position.z, Is.LessThanOrEqualTo(expected + 0.001f));
            Assert.That(s.Position.z, Is.GreaterThan(expected - 0.05f));
            Assert.IsTrue(s.IsGrounded);
            Assert.IsTrue(hitWall, "wall hit not reported");
            Assert.That(Vector3.Angle(wallNormal, Vector3.back), Is.LessThan(1f));
        }

        [Test]
        public void DynamicCosmeticBody_DoesNotBlock()
        {
            MotorState s = Spawn(new Vector3(0f, 0f, -6f));
            for (int i = 0; i < 60; i++)
                Step(1, ref s, new Vector3(0f, 0f, 5f), out _); // passes through the crate at z = -3
            Assert.AreEqual(-1f, s.Position.z, 0.05f);
            Assert.AreEqual(0f, s.Position.x, 0.001f);
        }

        [Test]
        public void TwoCharacters_Overlapping_DoNotBlockEachOther()
        {
            MotorState a = Spawn(new Vector3(-1f, 0f, 0f));
            MotorState b = Spawn(new Vector3(0f, 0f, 0f));
            Step(2, ref b, Vector3.zero, out _);
            KccCharacterMotor.SyncPhysics(); // B's capsule really is in the physics scene

            int characterMask = 1 << SimPhysicsLayers.Character;
            Assert.IsTrue(
                Physics.CheckSphere(b.Position + Vector3.up * 0.9f, 0.1f, characterMask,
                    QueryTriggerInteraction.Ignore),
                "sanity: B's capsule should be present in the physics scene");
            Assert.AreEqual(SimPhysicsLayers.Character, _motor.GetMotor(2).gameObject.layer);

            for (int i = 0; i < 60; i++)
            {
                Step(1, ref a, new Vector3(2f, 0f, 0f), out MotorHits hits);
                Assert.AreEqual(0, hits.HitWall, $"A was blocked by B at tick {i}");
                Step(2, ref b, Vector3.zero, out _);
                KccCharacterMotor.SyncPhysics();
            }

            Assert.AreEqual(1f, a.Position.x, 0.02f);
            Assert.AreEqual(0f, a.Position.z, 0.001f);
            Assert.AreEqual(0f, b.Position.x, 0.001f, "B must not be pushed (soft separation is the sim's job)");
        }

        [Test]
        public void SaveRestoreReplay_GivesIdenticalMotorStateBytes()
        {
            const int n = 150;
            MotorState s1 = Spawn(new Vector3(0f, 0.3f, 0f));
            MotorState s2 = Spawn(new Vector3(1.5f, 0f, 1f));
            // Warm up so the saved state is mid-motion (grounded, moving).
            for (int t = 0; t < 20; t++)
            {
                StepScripted(1, ref s1, t);
                StepScripted(2, ref s2, t + 7);
            }

            MotorState save1 = s1, save2 = s2;
            var hashes = new ulong[n];
            for (int t = 0; t < n; t++)
            {
                MotorHits h1 = StepScripted(1, ref s1, 20 + t);
                MotorHits h2 = StepScripted(2, ref s2, 27 + t);
                hashes[t] = Combine(StateHash.Of(s1), StateHash.Of(s2), StateHash.Of(h1), StateHash.Of(h2));
            }

            ulong final1 = StateHash.Of(s1), final2 = StateHash.Of(s2);

            // Restore and replay.
            s1 = save1;
            s2 = save2;
            for (int t = 0; t < n; t++)
            {
                MotorHits h1 = StepScripted(1, ref s1, 20 + t);
                MotorHits h2 = StepScripted(2, ref s2, 27 + t);
                ulong h = Combine(StateHash.Of(s1), StateHash.Of(s2), StateHash.Of(h1), StateHash.Of(h2));
                Assert.AreEqual(hashes[t], h, $"divergence at replay tick {t}");
            }

            Assert.AreEqual(final1, StateHash.Of(s1));
            Assert.AreEqual(final2, StateHash.Of(s2));
        }

        [Test]
        public void NoStateLeak_UnrelatedTicksBetweenRuns_DoNotChangeResult()
        {
            const int n = 90;
            MotorState start = Spawn(new Vector3(0f, 0f, 1f));
            for (int t = 0; t < 10; t++) StepScripted(1, ref start, t);

            // Run A.
            MotorState a = start;
            var hashesA = new ulong[n];
            for (int t = 0; t < n; t++)
                hashesA[t] = Combine(0, StateHash.Of(StepScripted(1, ref a, 100 + t)), StateHash.Of(a), 0);

            // Unrelated ticks on the same motor host: airborne, jumping, grinding the wall, different rotation.
            MotorState other = Spawn(new Vector3(4f, 2f, 2.5f));
            other.Rotation = Quaternion.Euler(0f, 123f, 0f);
            for (int t = 0; t < 60; t++)
            {
                if (t == 30)
                {
                    other.UngroundTicks = 3;
                    other.VerticalVelocity = 6f;
                }

                StepScripted(1, ref other, 500 + t);
            }

            // Run B from the same start.
            MotorState b = start;
            for (int t = 0; t < n; t++)
            {
                ulong h = Combine(0, StateHash.Of(StepScripted(1, ref b, 100 + t)), StateHash.Of(b), 0);
                Assert.AreEqual(hashesA[t], h, $"state leak: divergence at tick {t}");
            }

            // Run C: same start on a different (fresh) host must match too.
            MotorState c = start;
            for (int t = 0; t < n; t++)
            {
                ulong h = Combine(0, StateHash.Of(StepScripted(9, ref c, 100 + t)), StateHash.Of(c), 0);
                Assert.AreEqual(hashesA[t], h, $"host-dependent result at tick {t}");
            }
        }

        [Test]
        public void SimRunner_RollbackTorture_WithRealKcc_HasZeroDivergences()
        {
            var runner = new SimRunner(_motor, null, SimConstants.DefaultHistoryTicks, 1234);
            ref WorldState w = ref runner.World;
            int e1 = WorldStateOps.AddCharacter(ref w,
                new CharacterSpawn { Position = new Vector3(0f, 0f, 0f), Rotation = Quaternion.identity });
            int e2 = WorldStateOps.AddCharacter(ref w,
                new CharacterSpawn { Position = new Vector3(0.3f, 1f, 0f), Rotation = Quaternion.identity });
            // Both characters run under gravity with the real movement modes (task 05 fixed the grounded
            // VerticalVelocity accumulation that used to need gravity disabled on e1).
            runner.SaveSnapshot();

            var rng = new System.Random(42);
            var inputs = new TickInputs();
            for (int i = 0; i < 200; i++)
            {
                ref TickInput i1 = ref inputs.ForEntity(e1);
                i1.Move = new Vector2(0.12f, 1f); // walks into the wall (yaw 0 = +Z)
                i1.ButtonsHeld = 0;
                i1.SetHeld(InputButton.Jump, i % 45 >= 20 && i % 45 < 30);
                i1.SetHeld(InputButton.Dodge, i >= 100);
                ref TickInput i2 = ref inputs.ForEntity(e2);
                i2.Move = new Vector2(-0.9f, 0.45f); // crosses e1
                i2.CameraYawDegrees = i * 1.5f;
                i2.ButtonsHeld = 0;
                i2.SetHeld(InputButton.Jump, i % 37 >= 5 && i % 37 < 9);
                runner.Step(in inputs);
                ulong before = runner.Hash();
                int depth = rng.Next(1, 9);
                if (runner.Tick - depth < 0) continue;
                Assert.IsTrue(runner.RollbackAndReplay(runner.Tick - depth));
                Assert.AreEqual(before, runner.Hash(),
                    $"divergence after rollback depth {depth} at tick {runner.Tick}");
            }

            MotorState m = runner.World.Character(e1).Motor;
            Assert.That(m.Position.z, Is.LessThanOrEqualTo(WallFaceZ - _config.CapsuleRadius + 0.001f),
                $"pos {m.Position} vv {m.VerticalVelocity} grounded {m.IsGrounded} base {m.BaseVelocity}");
        }

        // ---------------- Helpers ----------------

        private static GameObject Box(string name, Vector3 center, Vector3 size, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.position = center;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        private static MotorState Spawn(Vector3 position)
        {
            return new MotorState
            {
                Position = position,
                Rotation = Quaternion.identity,
                PreviousRotation = Quaternion.identity,
                GroundNormal = Vector3.up,
                InnerGroundNormal = Vector3.up,
                OuterGroundNormal = Vector3.up,
            };
        }

        /// <summary>Minimal stand-in for the velocity/motor phases: gravity unless grounded, sim-owned unground ticks.</summary>
        private MotorHits Step(int entityId, ref MotorState s, Vector3 planar, out MotorHits hits)
        {
            if (s.IsGrounded && s.UngroundTicks == 0 && s.VerticalVelocity < 0f) s.VerticalVelocity = 0f;
            s.VerticalVelocity += MovementTuning.Default.Gravity * Dt;
            s.PlanarVelocity = planar;
            s.PreviousPosition = s.Position;
            s.PreviousRotation = s.Rotation;

            Quaternion rot = planar.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(planar.normalized, Vector3.up)
                : s.Rotation;
            hits = default;
            _motor.Move(entityId, ref s, planar + Vector3.up * s.VerticalVelocity, rot, Dt, ref hits);
            if (s.UngroundTicks > 0) s.UngroundTicks--;
            return hits;
        }

        /// <summary>Deterministic varied input: direction changes, wall runs and periodic jumps.</summary>
        private MotorHits StepScripted(int entityId, ref MotorState s, int t)
        {
            float angle = (t * 7 % 360) * Mathf.Deg2Rad;
            Vector3 planar = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * (t % 40 < 20 ? 4f : 1.5f);
            if (t % 50 == 25 && s.IsGrounded)
            {
                s.UngroundTicks = 3;
                s.VerticalVelocity = 5f;
            }

            return Step(entityId, ref s, planar, out _);
        }

        private static ulong Combine(ulong a, ulong b, ulong c, ulong d)
        {
            unchecked
            {
                ulong h = 1469598103934665603UL;
                h = (h ^ a) * 1099511628211UL;
                h = (h ^ b) * 1099511628211UL;
                h = (h ^ c) * 1099511628211UL;
                h = (h ^ d) * 1099511628211UL;
                return h;
            }
        }
    }
}