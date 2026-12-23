using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>
    /// Test-only projectile stepper (M3-Plan decision: the real projectile phase is M5). Integrates gravity + velocity
    /// and a lifetime on <see cref="ProjectileState"/>s in <see cref="WorldState"/>; no hits. Spawning is a pure
    /// function of the world tick, so rollback replays reproduce it. Exists to prove that projectiles in flight
    /// round-trip through snapshots / hashing / rollback.
    /// </summary>
    public static class ProjectileStepper
    {
        public const int LifetimeTicks = 90;
        public const int SpawnIntervalTicks = 15;

        public static void Step(ref WorldState world)
        {
            float dt = SimConstants.FixedDt;
            for (int i = 0; i < ProjectileArray.Capacity; i++)
            {
                ref ProjectileState p = ref world.ProjectileAt(i);
                if (p.Active == 0) continue;
                p.Velocity.y -= 9.81f * dt;
                p.Position += p.Velocity * dt;
                p.TicksAlive++;
                if (p.TicksAlive >= LifetimeTicks || p.Position.y < -5f)
                    WorldStateOps.DespawnProjectile(ref world, i);
            }

            if (world.Tick % SpawnIntervalTicks != 0) return;
            for (int owner = 1; owner <= 2; owner++)
            {
                if (!world.IsCharacterActive(owner)) continue;
                Vector3 pos = world.Character(owner).Motor.Position + Vector3.up * 1.2f;
                WorldStateOps.SpawnProjectile(ref world, owner, 3, pos,
                    new Vector3(8f, 4f + owner, owner == 1 ? 1f : -1f), ProjectileFlags.None);
            }
        }
    }

    /// <summary>
    /// Wraps <see cref="FlatGroundTestMotor"/> and steps the test projectiles from the per-tick prop-collider sync
    /// callback (phase 9), the one per-tick hook the sim gives a motor. The world is mutated through the `in` reference,
    /// which is fine for a test: it is the live world being simulated.
    /// </summary>
    public sealed class ProjectileSteppingMotor : ICharacterMotor, ISimWorldQuery, ISimPropColliders
    {
        public readonly FlatGroundTestMotor Inner = new FlatGroundTestMotor();

        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt,
            ref MotorHits hits) => Inner.Move(entityId, ref state, desiredVelocity, desiredRotation, dt, ref hits);

        public bool HasGround(Vector3 position, float maxDrop) => Inner.HasGround(position, maxDrop);
        public bool LineOfSight(Vector3 from, Vector3 to) => Inner.LineOfSight(from, to);

        public unsafe void SyncProps(in WorldState world)
        {
            fixed (WorldState* p = &world) ProjectileStepper.Step(ref *p);
        }
    }
}
