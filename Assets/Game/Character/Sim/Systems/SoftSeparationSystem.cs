using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Phase 10 (Design/03, M3 plan "Soft separation"). Overlapping character capsules (XZ distance below two radii plus a
    /// vertical overlap) are pushed apart along the centre line. The overlap depth, capped at
    /// <see cref="CombatTuning.MaxSeparationPerTick"/>, is split by mobility weight (<see cref="CombatTuning.MassWeight"/>
    /// of <see cref="CharacterState.MassClass"/>): character i moves depth * w_i / (w_i + w_j), so heavier classes move
    /// less and the result is symmetric. The push is only <b>accumulated</b> into <see cref="MotorState.SeparationPush"/>;
    /// the next Motor step applies it through KCC, so the static world clamps it. Pairs run in (lower id, higher id) order;
    /// dead bodies and characters in an airborne Forced reaction (launched things pass over) are skipped.
    /// </summary>
    public static class SoftSeparationSystem
    {
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            ref readonly CombatTuning tuning = ref ctx.Tables.Tuning.Combat;
            float maxPush = tuning.MaxSeparationPerTick;
            if (!(maxPush > 0f)) return;
            float radius = tuning.BodyCapsuleRadius;
            float height = tuning.BodyCapsuleHeight;
            float minDist = 2f * radius;

            for (int a = 0; a < CharacterArray.Capacity; a++)
            {
                ref CharacterState ca = ref world.CharacterAtSlot(a);
                if (!Participates(in ca, in ctx)) continue;
                for (int b = a + 1; b < CharacterArray.Capacity; b++)
                {
                    ref CharacterState cb = ref world.CharacterAtSlot(b);
                    if (!Participates(in cb, in ctx)) continue;

                    Vector3 pa = ca.Motor.Position, pb = cb.Motor.Position;
                    if (Mathf.Abs(pa.y - pb.y) >= height) continue;
                    float dx = pb.x - pa.x, dz = pb.z - pa.z;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= minDist * minDist) continue;

                    float dist = Mathf.Sqrt(distSq);
                    float nx, nz;
                    if (dist > 1e-4f)
                    {
                        nx = dx / dist;
                        nz = dz / dist;
                    }
                    else
                    {
                        // Exactly stacked: deterministic axis (lower id goes -X, higher id +X).
                        nx = 1f;
                        nz = 0f;
                    }

                    float wa = tuning.MassWeight(ca.MassClass), wb = tuning.MassWeight(cb.MassClass);
                    float wSum = wa + wb;
                    if (!(wSum > 0f)) continue;
                    float depth = Mathf.Min(minDist - dist, maxPush);
                    float moveA = depth * wa / wSum, moveB = depth * wb / wSum;
                    ca.Motor.SeparationPush += new Vector3(-nx * moveA, 0f, -nz * moveA);
                    cb.Motor.SeparationPush += new Vector3(nx * moveB, 0f, nz * moveB);
                }
            }
        }

        private static bool Participates(in CharacterState c, in SimContext ctx)
        {
            if (c.Active == 0 || c.HasFlag(CharacterFlags.Dead)) return false;
            // Launched characters pass over others (airborne Forced reaction).
            if (c.Action.ActionId != 0 && ctx.Tables.TryGetAction(c.Action.ActionId, out ActionRow row)
                && (row.Flags & ActionFlags.ForcedReaction) != 0
                && ((row.Flags & ActionFlags.Ungrounded) != 0 || c.Motor.IsStableOnGround == 0))
                return false;
            return true;
        }
    }
}
