using System.Collections.Generic;
using Game.Character.Motor.KCC;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>
    /// M3 task 05 against real PhysX: sim prop collider sync (enabled flag follows <c>WorldState.Props</c>, also after a
    /// rollback-style restore), static-only line of sight, and a push that cannot enter a wall.
    /// </summary>
    public class KccPropSyncTests
    {
        private const float Dt = SimConstants.FixedDt;
        private readonly List<GameObject> _scene = new List<GameObject>();
        private KccCharacterMotor _motor;
        private KccMotorConfig _config;
        private WorldState[] _world;
        private int _propId;
        private BoxCollider _barrel;

        [SetUp]
        public void SetUp()
        {
            Assert.IsTrue(Application.isPlaying);
            Assert.IsTrue(SimPhysicsLayers.AllDefined);
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(100f, 1f, 100f), SimPhysicsLayers.StaticWorld);
            Box("Wall", new Vector3(10f, 1.5f, 0f), new Vector3(1f, 3f, 20f), SimPhysicsLayers.StaticWorld); // near face x = 9.5
            _barrel = Box("Barrel", new Vector3(0f, 0.5f, 3f), new Vector3(1f, 1f, 1f), SimPhysicsLayers.SimProp);
            KccCharacterMotor.SyncPhysics();
            _config = KccMotorConfig.CreateDefault();
            _motor = new KccCharacterMotor(_config);

            _world = new WorldState[1];
            WorldStateOps.Reset(ref _world[0]);
            _propId = WorldStateOps.AddProp(ref _world[0], 1, new Vector3(0f, 0f, 3f), Quaternion.identity);
            _barrel.transform.position = new Vector3(0f, 0.5f, 3f);
            _motor.RegisterPropCollider(_propId, _barrel);
        }

        [TearDown]
        public void TearDown()
        {
            _motor.Dispose();
            foreach (GameObject go in _scene) Object.DestroyImmediate(go);
            _scene.Clear();
            Object.DestroyImmediate(_config);
        }

        private BoxCollider Box(string name, Vector3 center, Vector3 size, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.position = center;
            var b = go.AddComponent<BoxCollider>();
            b.size = size;
            _scene.Add(go);
            return b;
        }

        private static MotorState Spawn(Vector3 position) => new MotorState
        {
            Position = position, Rotation = Quaternion.identity, PreviousRotation = Quaternion.identity,
            GroundNormal = Vector3.up, InnerGroundNormal = Vector3.up, OuterGroundNormal = Vector3.up,
        };

        private float RunInto(Vector3 direction, int ticks)
        {
            MotorState s = Spawn(new Vector3(direction.x < 0.5f ? 0f : 5f, 0f, 0f));
            if (direction.z > 0.5f) s.Position = new Vector3(0f, 0f, 0f);
            _motor.SyncProps(in _world[0]);
            for (int i = 0; i < ticks; i++)
            {
                s.PlanarVelocity = direction * 5f;
                s.VerticalVelocity = s.IsGrounded ? 0f : -5f;
                s.PreviousPosition = s.Position;
                var hits = new MotorHits();
                _motor.Move(1, ref s, s.PlanarVelocity + Vector3.up * s.VerticalVelocity, Quaternion.identity, Dt, ref hits);
            }
            return direction.z > 0.5f ? s.Position.z : s.Position.x;
        }

        [Test]
        public void SolidProp_BlocksTheMotor_DestroyedProp_DoesNot_AndRollbackRestoresIt()
        {
            Assert.IsTrue(_world[0].Prop(_propId).IsSolid);
            float blocked = RunInto(Vector3.forward, 90);
            Assert.Less(blocked, 2.6f, "barrel face at z = 2.5 (+ skin) blocks the motor");

            // Destroyed (e.g. detonated): the collider is disabled by the sync.
            WorldState snapshot = _world[0];
            _world[0].Prop(_propId).Flags |= (byte)PropStateFlags.Destroyed;
            _motor.SyncProps(in _world[0]);
            Assert.IsFalse(_barrel.enabled);
            float free = RunInto(Vector3.forward, 90);
            Assert.Greater(free, 4f, "collider disabled: the motor walks through");

            // Rollback restore + replay: the world says solid again, so the sync re-enables the collider.
            _world[0] = snapshot;
            _motor.SyncProps(in _world[0]);
            Assert.IsTrue(_barrel.enabled);
            Assert.Less(RunInto(Vector3.forward, 90), 2.6f);

            // Replay reaches the detonation again: disabled again.
            _world[0].Prop(_propId).Flags |= (byte)PropStateFlags.Destroyed;
            _motor.SyncProps(in _world[0]);
            Assert.IsFalse(_barrel.enabled);
        }

        [Test]
        public void ClearedProp_DisablesCollider()
        {
            _world[0].Prop(_propId) = default;
            _motor.SyncProps(in _world[0]);
            Assert.IsFalse(_barrel.enabled);
        }

        [Test]
        public void LineOfSight_IsBlockedByStaticGeometry_ButNotBySimPropsOrCharacters()
        {
            Assert.IsTrue(_motor.LineOfSight(new Vector3(0f, 1f, 0f), new Vector3(0f, 1f, 6f)), "sim prop (barrel) does not block LOS");
            Assert.IsFalse(_motor.LineOfSight(new Vector3(5f, 1f, 0f), new Vector3(14f, 1f, 0f)), "wall at x = 9.5 blocks");
            Assert.IsTrue(_motor.LineOfSight(new Vector3(5f, 1f, 0f), new Vector3(9f, 1f, 0f)));
        }

        [Test]
        public void SeparationPush_AgainstAWall_DoesNotEnterTheWall()
        {
            MotorState s = Spawn(new Vector3(9.0f, 0f, 0f));
            for (int i = 0; i < 20; i++)
            {
                // Same path the sim uses: SeparationPush / dt becomes planar velocity for the Motor step.
                s.PlanarVelocity = new Vector3(0.05f, 0f, 0f) / Dt;
                s.VerticalVelocity = s.IsGrounded ? 0f : -5f;
                var hits = new MotorHits();
                _motor.Move(1, ref s, s.PlanarVelocity + Vector3.up * s.VerticalVelocity, Quaternion.identity, Dt, ref hits);
            }
            Assert.LessOrEqual(s.Position.x, 9.5f - _config.CapsuleRadius + 0.02f, "the capsule stays outside the wall");
        }
    }
}
