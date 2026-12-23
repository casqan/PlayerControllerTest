using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Phase 11 (M3 task 02, Design/07): swept melee hit generation. For every active attacker with an open Hitbox window
    /// the spec's keyed shapes are sampled at the previous and the current action tick (posed by the attacker's previous
    /// and current motor pose), swept in sub-steps, and tested against each target's body capsule (characters in id
    /// order, then props in id order). Hits pass the per-window registry and PvPRules and become
    /// <see cref="PendingHit"/>s on the world queue; nothing is applied here (Reactions, phase 13, does that).
    /// </summary>
    public static unsafe class HitDetectionSystem
    {
        private const int MaxShapesPerTick = 8;

        private struct ShapePair
        {
            public WorldHitShape From;
            public WorldHitShape To;
            public int Steps;
        }

        /// <summary>Phase 11: swept hitboxes -> registry -> world queue (PendingHit, ascending target id per attacker).</summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            SimTables tables = ctx.Tables;
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState a = ref world.CharacterAtSlot(slot);
                if (a.Active == 0 || a.HasFlag(CharacterFlags.Dead) || a.Action.ActionId == 0) continue;
                if (a.TimeScale.DeltaFx <= 0) continue; // frozen by hit-stop: nothing re-hits
                if (!tables.TryGetAction(a.Action.ActionId, out ActionRow row)) continue;

                ReadOnlySpan<ActionWindowRow> windows = tables.Windows(in row);
                int t = a.Action.ElapsedTicksFx >> 16;
                int prevT = a.Action.StartWorldTick == ctx.Tick ? t : a.Action.PrevElapsedTicksFx >> 16;
                int seq = 0;
                for (int i = 0; i < windows.Length; i++)
                {
                    ref readonly ActionWindowRow w = ref windows[i];
                    if (w.Type != ActionWindowType.Hitbox || w.Param == 0) continue;
                    if (t < w.Start || t > w.End) continue;
                    if (!HitRegistryOps.IsWindow(in a.Hits, a.Action.ActionId, i)) continue;
                    if (!tables.TryGetHitboxSpec(w.Param, out HitboxSpecRow spec)) continue;
                    ProcessWindow(ref world, ref a, in ctx, in row, in w, i, in spec, t, prevT, ref seq);
                }
            }
        }

        /// <summary>
        /// Called by ActionSystem when a Hitbox window's start tick is crossed (action start tick 0 included): reset
        /// <see cref="CharacterState.Hits"/> (Count = 0, WindowActionId / WindowIndex / WindowOpenTick set).
        /// </summary>
        public static void OnHitboxOpen(ref CharacterState c, in SimContext ctx, int windowIndex, in ActionWindowRow window)
        {
            HitRegistryOps.Open(ref c.Hits, c.Action.ActionId, windowIndex, ctx.Tick);
        }

        // ---------------------------------------------------------------------------------------------

        private static void ProcessWindow(ref WorldState world, ref CharacterState a, in SimContext ctx, in ActionRow row,
            in ActionWindowRow w, int windowIndex, in HitboxSpecRow spec, int t, int prevT, ref int seq)
        {
            SimTables tables = ctx.Tables;
            ReadOnlySpan<HitShapeKey> keys = tables.Shapes(in spec);
            if (keys.Length == 0) return;


            int curRel = t - w.Start;
            bool windowFirstTick = prevT < w.Start || a.Action.StartWorldTick == ctx.Tick;
            int prevRel = windowFirstTick ? curRel : prevT - w.Start;

            Vector3 newPos = a.Motor.Position, oldPos = windowFirstTick ? newPos : a.Motor.PreviousPosition;
            Quaternion newRot = a.Motor.Rotation, oldRot = windowFirstTick ? newRot : a.Motor.PreviousRotation;

            ref readonly CombatTuning tune = ref tables.Tuning.Combat;
            Span<ShapePair> pairs = stackalloc ShapePair[MaxShapesPerTick];
            int groupSize = CountGroupSize(keys);
            int groups = keys.Length / groupSize;
            int shapeCount = Math.Min(groupSize, MaxShapesPerTick);
            for (int s = 0; s < shapeCount; s++)
            {
                SampleKey(keys, groupSize, groups, s, prevRel, out HitShapeKey kp);
                SampleKey(keys, groupSize, groups, s, curRel, out HitShapeKey kc);
                pairs[s].From = ToWorld(in kp, oldPos, oldRot);
                pairs[s].To = ToWorld(in kc, newPos, newRot);
                float angle = Quaternion.Angle(pairs[s].From.Rotation, pairs[s].To.Rotation);
                pairs[s].Steps = Mathf.Clamp(Mathf.CeilToInt(angle / Mathf.Max(1e-3f, tune.SweepSubStepDegrees)), 1,
                    Math.Max(1, (int)tune.MaxSweepSubSteps));
            }

            bool affectsSelf = spec.Has(HitboxFlags.AffectsSelf);
            int interval = spec.MultiHitIntervalTicks;

            // Characters in id order.
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState v = ref world.CharacterAtSlot(slot);
                if (v.Active == 0) continue;
                if (v.EntityId == a.EntityId && !affectsSelf) continue;
                if (v.HasFlag(CharacterFlags.Dead)) continue;

                int key = v.EntityId;
                int idx = HitRegistryOps.Find(in a.Hits, key);
                if (idx >= 0 && !(interval > 0 && t - a.Hits.LastHitActionTicks[idx] >= interval)) continue;

                Vector3 b0 = v.Motor.Position + new Vector3(0f, tune.BodyCapsuleRadius, 0f);
                Vector3 b1 = v.Motor.Position + new Vector3(0f, Mathf.Max(tune.BodyCapsuleRadius, tune.BodyCapsuleHeight - tune.BodyCapsuleRadius), 0f);
                if (!Touches(pairs, shapeCount, b0, b1, tune.BodyCapsuleRadius, out Vector3 contact, out float contactRadius)) continue;

                PvPResult pvp = PvPRules.Resolve(in a, in v, tables);
                if (!pvp.CanHit)
                {
                    ActionInput.Report(in ctx, v.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Rejected,
                        SimTransitionReason.HitIgnoredByPvP, a.Action.ActionId, 0, 0, a.EntityId, 1);
                    continue;
                }

                if (!Register(ref a, in ctx, idx, key, t)) continue;
                Emit(ref world, ref a, in ctx, in row, in spec, w.Param, PendingTargetKind.Character, v.EntityId,
                    in pvp, contact, contactRadius, ref seq);
            }

            // Props in id order.
            for (int slot = 0; slot < PropArray.Capacity; slot++)
            {
                ref PropState p = ref world.PropAtSlot(slot);
                if (!p.IsSolid || (p.Flags & (byte)PropStateFlags.Detonating) != 0) continue;
                if (!tables.TryGetPropDef(p.DefinitionId, out PropDefRow def)) continue;

                int key = HitRegistryOps.PropKey(p.PropId);
                int idx = HitRegistryOps.Find(in a.Hits, key);
                if (idx >= 0 && !(interval > 0 && t - a.Hits.LastHitActionTicks[idx] >= interval)) continue;

                float r = Mathf.Max(0.01f, def.BodyRadius);
                Vector3 b0 = p.Position + new Vector3(0f, r, 0f);
                Vector3 b1 = p.Position + new Vector3(0f, Mathf.Max(r, def.BodyHeight - r), 0f);
                if (!Touches(pairs, shapeCount, b0, b1, r, out Vector3 contact, out float contactRadius)) continue;
                if (!Register(ref a, in ctx, idx, key, t)) continue;

                PvPResult env = new PvPResult { CanHit = true, VictimSimHitStop = true, AttackerHitStopScale = 1f };
                Emit(ref world, ref a, in ctx, in row, in spec, w.Param, PendingTargetKind.Prop, p.PropId, in env,
                    contact, contactRadius, ref seq);
            }
        }

        private static int CountGroupSize(ReadOnlySpan<HitShapeKey> keys)
        {
            int n = 1;
            while (n < keys.Length && keys[n].Tick == keys[0].Tick) n++;
            return n;
        }

        /// <summary>Registry gate: re-hit updates the tick, otherwise add (false and logged when full).</summary>
        private static bool Register(ref CharacterState a, in SimContext ctx, int idx, int key, int actionTick)
        {
            if (idx >= 0)
            {
                a.Hits.LastHitActionTicks[idx] = actionTick;
                return true;
            }

            if (HitRegistryOps.TryAdd(ref a.Hits, key, actionTick)) return true;
            ActionInput.Report(in ctx, a.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Rejected,
                SimTransitionReason.HitRegistryFull, a.Action.ActionId, 0, 0, key, HitRegistry.Capacity);
            return false;
        }

        private static bool Touches(Span<ShapePair> pairs, int count, Vector3 b0, Vector3 b1, float bodyRadius,
            out Vector3 contact, out float contactRadius)
        {
            for (int s = 0; s < count; s++)
            {
                ref ShapePair p = ref pairs[s];
                WorldHitShape prev = p.From;
                for (int j = 1; j <= p.Steps; j++)
                {
                    WorldHitShape next = j == p.Steps ? p.To : WorldHitShape.Lerp(in p.From, in p.To, j / (float)p.Steps);
                    if (HitSweepMath.StepTouches(in prev, in next, b0, b1, bodyRadius))
                    {
                        contact = next.Center;
                        contactRadius = next.Extents.x;
                        return true;
                    }

                    prev = next;
                }
            }

            contact = default;
            contactRadius = 0f;
            return false;
        }

        /// <summary>
        /// Debug / gizmo helper: the current posed shapes of the character's open Hitbox windows (same sampling and posing
        /// as the sweep, at the current action tick and motor pose). Returns the number of shapes written.
        /// </summary>
        public static int SampleCurrentShapes(in CharacterState a, SimTables tables, Span<WorldHitShape> output)
        {
            int n = 0;
            if (a.Active == 0 || a.Action.ActionId == 0 || !tables.TryGetAction(a.Action.ActionId, out ActionRow row)) return 0;
            ReadOnlySpan<ActionWindowRow> windows = tables.Windows(in row);
            int t = a.Action.ElapsedTicksFx >> 16;
            for (int i = 0; i < windows.Length && n < output.Length; i++)
            {
                ref readonly ActionWindowRow w = ref windows[i];
                if (w.Type != ActionWindowType.Hitbox || w.Param == 0 || t < w.Start || t > w.End) continue;
                if (!tables.TryGetHitboxSpec(w.Param, out HitboxSpecRow spec)) continue;
                ReadOnlySpan<HitShapeKey> keys = tables.Shapes(in spec);
                if (keys.Length == 0) continue;
                int groupSize = CountGroupSize(keys);
                int groups = keys.Length / groupSize;
                for (int s = 0; s < Math.Min(groupSize, MaxShapesPerTick) && n < output.Length; s++)
                {
                    SampleKey(keys, groupSize, groups, s, t - w.Start, out HitShapeKey k);
                    output[n++] = ToWorld(in k, a.Motor.Position, a.Motor.Rotation);
                }
            }

            return n;
        }

        private static WorldHitShape ToWorld(in HitShapeKey k, Vector3 pos, Quaternion rot) => new WorldHitShape
        {
            Kind = k.Kind,
            Center = pos + rot * k.Center,
            Extents = k.Extents,
            Rotation = rot * k.Rotation,
        };

        /// <summary>Shape <paramref name="s"/> of a key group at relative tick <paramref name="rel"/> (lerp / slerp, held at the ends).</summary>
        private static void SampleKey(ReadOnlySpan<HitShapeKey> keys, int groupSize, int groups, int s, int rel, out HitShapeKey result)
        {
            int g = 0;
            while (g + 1 < groups && keys[(g + 1) * groupSize].Tick <= rel) g++;
            HitShapeKey a = keys[g * groupSize + s];
            if (rel <= a.Tick || g + 1 >= groups)
            {
                result = a;
                return;
            }

            HitShapeKey b = keys[(g + 1) * groupSize + s];
            float u = (rel - a.Tick) / (float)Math.Max(1, b.Tick - a.Tick);
            result = a;
            result.Center = Vector3.Lerp(a.Center, b.Center, u);
            result.Extents = Vector3.Lerp(a.Extents, b.Extents, u);
            result.Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, u);
        }

        private static void Emit(ref WorldState world, ref CharacterState a, in SimContext ctx, in ActionRow row,
            in HitboxSpecRow spec, int specId, PendingTargetKind kind, int targetId, in PvPResult pvp, Vector3 origin,
            float radius, ref int seq)
        {
            ref readonly CombatTuning tune = ref ctx.Tables.Tuning.Combat;
            int baseTicks = (int)(((long)spec.HitStopTicks * tune.HitStopGlobalMultiplierFx + (Fixed16.One >> 1)) >> 16);
            int attackerTicks = (int)(baseTicks * pvp.AttackerHitStopScale + 0.5f);

            byte flags = 0;
            if (spec.Has(HitboxFlags.AffectsSelf)) flags |= (byte)PendingHitFlags.AffectsSelf;
            if (spec.Has(HitboxFlags.Radial)) flags |= (byte)PendingHitFlags.Radial;
            if (spec.Has(HitboxFlags.Unblockable)) flags |= (byte)PendingHitFlags.Unblockable;
            if (spec.Has(HitboxFlags.IgnoreArmor)) flags |= (byte)PendingHitFlags.IgnoreArmor;

            var hit = new PendingHit
            {
                TargetId = targetId,
                SourceEntityId = a.EntityId,
                SourceSequence = seq++,
                SourceActionId = a.Action.ActionId,
                Impulse = a.Motor.Rotation * spec.ImpulseLocal,
                Origin = origin,
                Damage = spec.Damage,
                PoiseDamage = spec.PoiseDamage,
                HitboxSpecId = (ushort)specId,
                Kind = PendingHitKind.MeleeHit,
                Flags = flags,
                HitStopTicks = baseTicks,
                Radius = radius,
                ReactionOverrideId = spec.ReactionOverrideId,
                TargetKind = kind,
                // Attacker side, final values (global multiplier and PvP scale applied); Reactions skips them if the hit is blocked.
                AttackerHitStopTicks = attackerTicks,
                EnergyGain = spec.EnergyGain + row.EnergyGainOnHit,
            };
            WorldStateOps.PushPending(ref world, in hit);
        }
    }
}
