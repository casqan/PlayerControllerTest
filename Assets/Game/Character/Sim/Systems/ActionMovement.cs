using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Movement during actions (phase 8, before <see cref="VelocityComposer"/>; M2-Plan "Movement during actions").
    /// Movement modes (phase 7) have already produced their defaults; this applies the running action's overrides:
    /// LocomotionWeight (row value, or an open Locomotion window's Value; 1 without an action), GravityScale
    /// (<see cref="ActionFlags.OverrideGravityScale"/>), facing (= MotionYaw, turned toward the stick by Tracking windows
    /// by at most Value × crossed ticks, never during hit-stop) and the action motion: the cumulative code-curve /
    /// baked-root-motion displacement between PrevElapsedTicksFx and ElapsedTicksFx (linear interpolation, clamped at
    /// the last sample), rotated by MotionYaw and divided by (dt × time scale) so the motor's scale multiply yields the
    /// exact displacement (0 while frozen).
    /// <para>A completed action's final segment is played on the tick it ends (ActionSystem keeps Prev/Elapsed on
    /// completion; this system clears them), so the total distance equals the last sample.</para>
    /// <see cref="ActionFlags.StopAtLedge"/> (grounded only) and <see cref="ActionFlags.StopOnTargetContact"/> trim the
    /// motion. Stateless; writes only the given character; reads another character's position (read-only).
    /// </summary>
    public static class ActionMovement
    {
        public static void Tick(ref CharacterState c, ref WorldState world, in TickInput input, in SimContext ctx,
            out Vector3 actionMotion)
        {
            actionMotion = Vector3.zero;
            ref MovementState mv = ref c.Movement;
            ref ActionState a = ref c.Action;
            SimTables tables = ctx.Tables;

            int id = a.ActionId;
            bool tail = false;
            int prevFx = a.PrevElapsedTicksFx, elapsedFx = a.ElapsedTicksFx;
            if (id == 0)
            {
                mv.LocomotionWeight = 1f;
                if (elapsedFx == 0 && prevFx == 0) return;

                id = a.PreviousActionId; // completed this tick: play its last motion segment
                tail = true;
                a.ElapsedTicksFx = 0;
                a.PrevElapsedTicksFx = 0;
            }

            if (!tables.TryGetAction(id, out ActionRow row)) return;
            ReadOnlySpan<ActionWindowRow> windows = tables.Windows(in row);
            int cur = elapsedFx >> 16;

            if (!tail)
            {
                // Overrides: locomotion weight, gravity scale, facing.
                float weight = row.LocomotionWeight;
                for (int i = 0; i < windows.Length; i++)
                    if (windows[i].Type == ActionWindowType.Locomotion && windows[i].Start <= cur && windows[i].End >= cur)
                        weight = windows[i].Value;
                mv.LocomotionWeight = Mathf.Clamp01(weight);
                if (row.Has(ActionFlags.OverrideGravityScale)) mv.GravityScale = row.GravityScale;

                // Tracking: turn MotionYaw toward the stick by at most Value × crossed ticks.
                if (ActionSystem.CrossedRange(in a, out int lo, out int hi))
                {
                    float rate = 0f;
                    for (int i = 0; i < windows.Length; i++)
                        if (windows[i].Type == ActionWindowType.Tracking && windows[i].Overlaps(lo, hi) && windows[i].Value > rate)
                            rate = windows[i].Value;
                    if (rate > 0f && ActionInput.StickYaw(input.MoveX, input.MoveY, input.CameraYaw,
                            tables.Tuning.Movement.MoveDeadZone, out float stickYaw))
                        a.MotionYaw = Mathf.MoveTowardsAngle(a.MotionYaw, stickYaw, rate * (hi - lo + 1));
                }
            }

            // Motion samples.
            int scaleFx = c.TimeScale.DeltaFx;
            ReadOnlySpan<ActionMotionSample> samples = tables.Motion(in row);
            Vector3 disp = Vector3.zero;
            if (samples.Length > 0 && elapsedFx != prevFx)
            {
                Sample(samples, elapsedFx, out float f1, out float r1, out float y1);
                Sample(samples, prevFx, out float f0, out float r0, out float y0);
                a.MotionYaw += y1 - y0;
                float yaw = a.MotionYaw;
                disp = Quaternion.Euler(0f, yaw, 0f) * new Vector3(r1 - r0, 0f, f1 - f0);
                disp.y = 0f;
            }

            if (!tail) mv.DesiredRotation = Quaternion.Euler(0f, a.MotionYaw, 0f);

            if (scaleFx == 0 || disp == Vector3.zero) return;

            float dt = ctx.Dt;
            float scale = Fixed16.ToFloat(scaleFx);
            ref MotorState m = ref c.Motor;

            // StopAtLedge: grounded only; the next position (incl. locomotion / external) needs ground ahead.
            if (row.Has(ActionFlags.StopAtLedge) && MovementModes.IsGroundMode(mv.ModeId) &&
                ctx.Motor is ISimWorldQuery query)
            {
                Vector3 other = (mv.LocomotionVelocity * mv.LocomotionWeight + c.External.Planar) * (dt * scale);
                other.y = 0f;
                Vector3 next = m.Position + disp + other;
                if (!query.HasGround(next, tables.Tuning.Action.LedgeMaxDrop))
                {
                    if (ctx.Diagnostics != null)
                        ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Rejected,
                            SimTransitionReason.LedgeStop, id, 0, 0, cur);
                    return;
                }
            }

            // StopOnTargetContact: clamp the component toward the target at the contact distance.
            if (row.Has(ActionFlags.StopOnTargetContact))
            {
                int targetId = c.Targeting.LockOnTargetId != 0 ? c.Targeting.LockOnTargetId : c.Targeting.SoftTargetId;
                if (targetId != 0 && targetId != c.EntityId && world.IsCharacterActive(targetId))
                {
                    Vector3 to = world.Character(targetId).Motor.Position - m.Position;
                    to.y = 0f;
                    float dist = to.magnitude;
                    if (dist > 1e-5f)
                    {
                        Vector3 dir = to / dist;
                        float along = Vector3.Dot(disp, dir);
                        float allowed = Mathf.Max(0f, dist - tables.Tuning.Action.TargetContactDistance);
                        if (along > allowed)
                        {
                            disp -= dir * (along - allowed);
                            if (ctx.Diagnostics != null)
                                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action,
                                    SimTransitionOutcome.Accepted, SimTransitionReason.TargetContactStop, id, 0, 0,
                                    targetId, cur);
                        }
                    }
                }
            }

            actionMotion = disp / (dt * scale);
        }

        /// <summary>Cumulative motion at a 16.16 action time: linear interpolation, clamped at the last sample.</summary>
        private static void Sample(ReadOnlySpan<ActionMotionSample> s, int fx, out float forward, out float right,
            out float yaw)
        {
            int last = s.Length - 1;
            int k = fx >> 16;
            if (k >= last)
            {
                forward = s[last].Forward; right = s[last].Right; yaw = s[last].Yaw;
                return;
            }

            if (k < 0) k = 0;
            float f = (fx & 0xFFFF) / 65536f;
            ref readonly ActionMotionSample p = ref s[k];
            ref readonly ActionMotionSample q = ref s[k + 1];
            forward = p.Forward + (q.Forward - p.Forward) * f;
            right = p.Right + (q.Right - p.Right) * f;
            yaw = p.Yaw + (q.Yaw - p.Yaw) * f;
        }
    }
}
