using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Reactions phase (13, Design/06, 08; M3-Plan "Per-hit pipeline"): sorts the world queue by
    /// (TargetKind, TargetId, SourceEntityId, SourceSequence), applies each character-target hit (invulnerability, poise,
    /// health, tier, Forced action, impulse), then the hit-stop / energy effects, then wall and ground impacts of
    /// reacting characters. Stateless; cross-entity writes happen only here, from the queue.
    /// </summary>
    public static class ReactionSystem
    {
        // Per-entry bookkeeping in PendingHit.Reserved (queue entries are cleared after the phase).
        private const byte Applied = 1;
        private const byte VictimFreezes = 2;
        private const byte VictimCosmeticOnly = 4;

        /// <summary>
        /// Head of phase 8, per entity, before action movement / velocity composition: poise regen, applies
        /// <see cref="ReactionState.PendingImpulse"/> on the first tick the character is no longer frozen
        /// (<c>TimeScale.DeltaFx &gt; 0</c>; HitStopTicks is already 0 on the last frozen tick), snaps a tiny external
        /// velocity to rest and applies the reaction's juggle gravity scale.
        /// </summary>
        public static void ApplyPendingImpulse(ref CharacterState c, in SimContext ctx)
        {
            ref readonly CombatTuning ct = ref ctx.Tables.Tuning.Combat;
            RegenPoise(ref c, in ctx);

            TryRow(in c, in ctx, c.Reaction.Tier, out ReactionRow row);
            if (c.Reaction.HasPendingImpulse != 0 && c.TimeScale.DeltaFx > 0)
            {
                Vector3 p = c.Reaction.PendingImpulse;
                c.Reaction.PendingImpulse = Vector3.zero;
                c.Reaction.HasPendingImpulse = 0;
                AddImpulse(ref c, in ct, new Vector3(p.x, p.y, p.z), CapOf(in row, in ct), ct.UngroundTicksOnLaunch);
            }

            ref ExternalVelocity ext = ref c.External;
            if (ext.Planar != Vector3.zero && ext.Planar.sqrMagnitude < ct.ExternalRestSpeed * ct.ExternalRestSpeed)
                ext.Planar = Vector3.zero;

            // Juggle: a reaction row's gravity scale holds while its Forced action runs and the body is airborne.
            if (c.Reaction.Tier != ReactionTier.None && c.Movement.ModeId == MovementModeId.Airborne &&
                row.GravityScale > 0f && row.GravityScale != 1f && InReactionAction(in c, in ctx))
                c.Movement.GravityScale = row.GravityScale;
        }

        /// <summary>
        /// Phase 13: sort the queue by (TargetKind, TargetId, SourceEntityId, SourceSequence), apply Character-target
        /// entries in that order, then hit-stop / energy effects, then wall / ground impacts. Prop-target entries are left
        /// to <see cref="PropSystem.Run"/> (the sort puts them last). The queue is cleared by WorldSimulation afterwards.
        /// </summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            EndFinishedReactions(ref world, in ctx);

            int count = world.Pending.Count;
            if (count > 1) SortQueue(ref world, count);

            for (int i = 0; i < count; i++) world.PendingAt(i).Reserved = 0;

            // Pass 1: hits on characters, each target sees its hits in sequence.
            for (int i = 0; i < count; i++)
            {
                ref PendingHit h = ref world.PendingAt(i);
                if (h.TargetKind != PendingTargetKind.Character) continue;
                if (h.Kind == PendingHitKind.HitStopOnly || h.Kind == PendingHitKind.Effect || h.Kind == PendingHitKind.None) continue;
                ApplyHit(ref world, in ctx, ref h);
            }

            // Pass 2: hit-stop and energy, after the whole queue, so order within the tick does not matter.
            for (int i = 0; i < count; i++)
            {
                ref PendingHit h = ref world.PendingAt(i);
                if (h.TargetKind != PendingTargetKind.Character) continue;
                if (h.Kind == PendingHitKind.HitStopOnly)
                {
                    if (LinkedHitBlocked(ref world, count, in h)) continue;
                    ApplyAttackerEffect(ref world, in ctx, in h, h.TargetId);
                }
                else if ((h.Reserved & Applied) != 0)
                {
                    ApplyVictimHitStop(ref world, in ctx, in h);
                    if ((h.AttackerHitStopTicks > 0 || h.EnergyGain > 0f) && h.SourceEntityId > 0 &&
                        !HasCompanion(ref world, count, in h))
                        ApplyAttackerEffect(ref world, in ctx, in h, h.SourceEntityId);
                }
            }

            // Pass 3: wall / ground impacts of reacting characters, from this tick's motor hits.
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                ApplyImpacts(ref c, in ctx, ref world.Events);
            }
        }

        // ---------------- per-hit pipeline ----------------

        private static void ApplyHit(ref WorldState world, in SimContext ctx, ref PendingHit h)
        {
            int tick = ctx.Tick;
            SimTables tables = ctx.Tables;
            ref readonly CombatTuning ct = ref tables.Tuning.Combat;
            if ((uint)(h.TargetId - 1) >= CharacterArray.Capacity) return;
            ref CharacterState v = ref world.CharacterAtSlot(h.TargetId - 1);
            if (v.Active == 0 || v.EntityId != h.TargetId) return;
            int src = h.SourceEntityId;
            bool affectsSelf = (h.Flags & (byte)PendingHitFlags.AffectsSelf) != 0;

            // 1. Validity and PvPRules.
            bool hasAttacker = src > 0 && (uint)(src - 1) < CharacterArray.Capacity && world.CharacterAtSlot(src - 1).Active != 0;
            if (hasAttacker && src == v.EntityId && !affectsSelf)
            {
                Drop(in ctx, in v, src, 3);
                return;
            }

            PvPResult pvp;
            if (hasAttacker)
            {
                ref CharacterState a = ref world.CharacterAtSlot(src - 1);
                // An ownerless / dead owner's explosion is environmental: the dead owner does not cancel it.
                pvp = h.Kind == PendingHitKind.Explosion && a.HasFlag(CharacterFlags.Dead)
                    ? PvPRules.ResolveEnvironment(in v)
                    : PvPRules.Resolve(in a, in v, tables);
            }
            else pvp = PvPRules.ResolveEnvironment(in v);

            if (!pvp.CanHit)
            {
                int why = v.HasFlag(CharacterFlags.Dead) ? 2
                    : hasAttacker && world.CharacterAtSlot(src - 1).Team != 0 && world.CharacterAtSlot(src - 1).Team == v.Team ? 1 : 3;
                Drop(in ctx, in v, src, why);
                return;
            }

            // 2. Invulnerable: no damage, impulse, poise or hit-stop; the attacker gets nothing either.
            bool byGrace = v.Reaction.InvulnUntilTick > 0 && tick <= v.Reaction.InvulnUntilTick;
            if (byGrace || ForcedActions.OpenWindow(in v, in ctx, ActionWindowType.Invulnerable, out _))
            {
                SimEvent be = SimEvents.Create(tick, SimEventType.HitBlockedByInvuln, v.EntityId, v.Motor.Position,
                    h.SourceActionId, SimEvents.CombatWindowKey(src, 0), h.SourceSequence, src);
                SimEvents.Emit(ref world.Events, in be);
                if (ctx.Diagnostics != null)
                    ActionInput.Report(in ctx, v.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Rejected,
                        SimTransitionReason.HitIgnoredInvulnerable, h.SourceActionId, 0, 0, src, byGrace ? 1 : 0);
                return;
            }

            bool hasArch = tables.TryGetArchetypeOf(in v, out CharacterArchetypeRow arch);
            float mass = hasArch && arch.Mass > 0f ? arch.Mass : 1f;
            HitboxSpecRow spec = default;
            if (h.HitboxSpecId != 0) tables.TryGetHitboxSpec(h.HitboxSpecId, out spec);
            bool ignoreArmor = (h.Flags & (byte)PendingHitFlags.IgnoreArmor) != 0;

            // 3. Poise (SuperArmor adds to the effective poise while its window is open).
            float bonus = 0f;
            bool armorWindow = !ignoreArmor && ForcedActions.OpenWindow(in v, in ctx, ActionWindowType.SuperArmor, out bonus);
            if (!armorWindow) bonus = 0f;
            bool poiseWasIntact = v.Poise.Current > 0f;
            if (h.PoiseDamage > 0f)
            {
                v.Poise.Current -= h.PoiseDamage;
                v.Poise.LastDamagedTick = tick;
                v.Poise.RegenDelayTicks = hasArch && arch.PoiseRegenDelayTicks > 0 ? arch.PoiseRegenDelayTicks : ct.PoiseRegenDelayTicks;
            }

            float effective = v.Poise.Current + bonus;
            bool broke = effective <= 0f;

            // 4. Health.
            float damage = h.Damage > 0f ? h.Damage : 0f;
            float healthBefore = v.Resources.Health.Current;
            if (damage > 0f)
            {
                v.Resources.Health.Current = Mathf.Max(0f, healthBefore - damage);
                v.Resources.Health.LastSpentTick = tick;
            }

            bool dies = damage > 0f && v.Resources.Health.Current <= 0f;

            // 5. Tier.
            bool airborneReaction = v.Movement.ModeId == MovementModeId.Airborne && InReactionAction(in v, in ctx);
            bool absorbed = armorWindow && !broke && !dies;
            ReactionTier tier;
            if (dies) tier = ReactionTier.Death;
            else if (absorbed) tier = ReactionTier.None;
            else if (!broke && h.ReactionOverrideId == 0) tier = damage > 0f ? ReactionTier.Flinch : ReactionTier.None;
            else
            {
                tier = ReactionTier.Stagger;
                if (hasArch)
                {
                    float m = h.Impulse.magnitude / mass;
                    tier = m < arch.KnockbackImpulse ? ReactionTier.Stagger : m < arch.LaunchImpulse ? ReactionTier.Knockback : ReactionTier.Launch;
                }

                if (spec.MinReaction > tier) tier = spec.MinReaction;
                if ((h.Impulse.y > 0f || airborneReaction) && tier < ReactionTier.Launch) tier = ReactionTier.Launch;
                if (tier < ReactionTier.Stagger) tier = ReactionTier.Stagger;
            }

            if (ctx.Diagnostics != null && absorbed)
                ActionInput.Report(in ctx, v.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Accepted,
                    SimTransitionReason.PoiseAbsorbed, h.SourceActionId, 0, 0, src, Mathf.RoundToInt(effective), damage);

            tables.TryGetReaction(hasArch ? arch.ReactionSetId : 0, tier, out ReactionRow row);
            if (tier == ReactionTier.None || tier == ReactionTier.Flinch) row.ImpulseMultiplier = 1f;
            else if (row.ImpulseMultiplier <= 0f && row.ForcedActionId == 0) row.ImpulseMultiplier = 1f;

            // 6. Poise break, then the Forced action.
            if (broke && poiseWasIntact && !dies)
            {
                v.Poise.LastBrokenTick = tick;
                SimEvent pe = SimEvents.Create(tick, SimEventType.PoiseBroken, v.EntityId, v.Motor.Position,
                    h.SourceActionId, SimEvents.CombatWindowKey(src, 0), h.SourceSequence, src);
                SimEvents.Emit(ref world.Events, in pe);
            }

            if (tier >= ReactionTier.Stagger)
            {
                int actionId = h.ReactionOverrideId != 0 && tier != ReactionTier.Death ? h.ReactionOverrideId : row.ForcedActionId;
                bool started = false;
                if (actionId != 0)
                    started = ForcedActions.Start(ref v, in ctx, ref world.Events, actionId, ActionStartKind.Forced, tier == ReactionTier.Death);
                if (started || actionId == 0 || tier == ReactionTier.Death)
                {
                    v.Reaction.Tier = tier;
                    v.Reaction.StartTick = tick;
                    v.Reaction.ReactionId = (ushort)actionId;
                    SimEvent re = SimEvents.Create(tick, SimEventType.ReactionStarted, v.EntityId, v.Motor.Position,
                        actionId, SimEvents.CombatWindowKey(src, 0), h.SourceSequence, (int)tier, (ushort)actionId);
                    SimEvents.Emit(ref world.Events, in re);
                }
            }

            // 7. Impulse.
            float scale = absorbed ? ct.SuperArmorImpulseScale : tier == ReactionTier.Flinch || tier == ReactionTier.None ? ct.FlinchImpulseScale : 1f;
            Vector3 dv = h.Impulse / mass * (row.ImpulseMultiplier * ct.ImpulseMultiplier * scale);
            v.Reaction.LastHitTick = tick;
            v.Reaction.LastHitSource = src;
            v.Reaction.LastHitSequence = h.SourceSequence;
            v.Reaction.LastImpulseMagnitude = dv.magnitude;

            byte flags = Applied;
            if (pvp.VictimSimHitStop) { if (h.HitStopTicks > 0) flags |= VictimFreezes; }
            else if (h.HitStopTicks > 0) flags |= VictimCosmeticOnly;
            h.Reserved = flags;

            if (dv != Vector3.zero)
            {
                bool defer = v.TimeScale.HitStopTicks > 0 || (flags & VictimFreezes) != 0 || v.Reaction.HasPendingImpulse != 0;
                if (defer)
                {
                    v.Reaction.PendingImpulse.x += dv.x;
                    v.Reaction.PendingImpulse.z += dv.z;
                    if (dv.y != 0f) v.Reaction.PendingImpulse.y = dv.y;
                    v.Reaction.HasPendingImpulse = 1;
                    if (ctx.Diagnostics != null)
                        ActionInput.Report(in ctx, v.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Accepted,
                            SimTransitionReason.PendingImpulseDeferred, h.SourceActionId, 0, 0, src,
                            Mathf.Max(v.TimeScale.HitStopTicks, h.HitStopTicks), dv.magnitude);
                }
                else AddImpulse(ref v, in ct, dv, CapOf(in row, in ct), ct.UngroundTicksOnLaunch);
            }

            // 8. Events.
            SimEvent hl = SimEvents.Create(tick, SimEventType.HitLanded, v.EntityId, v.Motor.Position, h.SourceActionId,
                SimEvents.CombatWindowKey(src, 0), h.SourceSequence, 0, SimEvents.PackHitLanded(tier, src));
            hl.ParamF0 = damage;
            SimEvents.Emit(ref world.Events, in hl);

            if (dies && !((CharacterHitFlags)v.HitFlags).HasFlag(CharacterHitFlags.DeathHandled))
            {
                v.Flags |= CharacterFlags.Dead;
                v.HitFlags |= (byte)CharacterHitFlags.DeathHandled;
                SimEvent de = SimEvents.Create(tick, SimEventType.Died, v.EntityId, v.Motor.Position, h.SourceActionId,
                    SimEvents.CombatWindowKey(src, 0), h.SourceSequence, 0, src);
                de.ParamF0 = dv.magnitude;
                SimEvents.Emit(ref world.Events, in de);
            }
        }

        private static void Drop(in SimContext ctx, in CharacterState v, int src, int why)
        {
            if (ctx.Diagnostics != null)
                ActionInput.Report(in ctx, v.EntityId, SimTransitionSubject.Hit, SimTransitionOutcome.Rejected,
                    SimTransitionReason.HitIgnoredByPvP, 0, 0, 0, src, why);
        }

        // ---------------- hit-stop / energy ----------------

        private static void ApplyVictimHitStop(ref WorldState world, in SimContext ctx, in PendingHit h)
        {
            ref CharacterState v = ref world.CharacterAtSlot(h.TargetId - 1);
            int src = h.SourceEntityId;
            if ((h.Reserved & VictimFreezes) != 0)
            {
                if (h.HitStopTicks > v.TimeScale.HitStopTicks) v.TimeScale.HitStopTicks = h.HitStopTicks; // longer wins, no stacking
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.HitStopStarted, v.EntityId, v.Motor.Position,
                    h.SourceActionId, SimEvents.CombatWindowKey(src, 0), h.SourceSequence, v.TimeScale.HitStopTicks, 0);
                SimEvents.Emit(ref world.Events, in e);
            }
            else if ((h.Reserved & VictimCosmeticOnly) != 0)
            {
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.HitStopStarted, v.EntityId, v.Motor.Position,
                    h.SourceActionId, SimEvents.CombatWindowKey(src, 0), h.SourceSequence, h.HitStopTicks, 1);
                SimEvents.Emit(ref world.Events, in e);
            }
        }

        private static void ApplyAttackerEffect(ref WorldState world, in SimContext ctx, in PendingHit h, int attackerId)
        {
            if ((uint)(attackerId - 1) >= CharacterArray.Capacity) return;
            ref CharacterState a = ref world.CharacterAtSlot(attackerId - 1);
            if (a.Active == 0 || a.EntityId != attackerId) return;
            if (h.AttackerHitStopTicks > 0)
            {
                if (h.AttackerHitStopTicks > a.TimeScale.HitStopTicks) a.TimeScale.HitStopTicks = h.AttackerHitStopTicks;
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.HitStopStarted, a.EntityId, a.Motor.Position,
                    h.SourceActionId, SimEvents.CombatWindowKey(a.EntityId, 0), h.SourceSequence, a.TimeScale.HitStopTicks, 0);
                SimEvents.Emit(ref world.Events, in e);
            }

            if (h.EnergyGain > 0f)
            {
                ref ResourcePool en = ref a.Resources.Energy;
                en.Current = Mathf.Min(en.Max, en.Current + h.EnergyGain);
            }
        }

        private static bool HasCompanion(ref WorldState world, int count, in PendingHit h)
        {
            for (int j = 0; j < count; j++)
            {
                ref PendingHit o = ref world.PendingAt(j);
                if (o.Kind == PendingHitKind.HitStopOnly && o.TargetKind == PendingTargetKind.Character &&
                    o.SourceEntityId == h.SourceEntityId && o.SourceSequence == h.SourceSequence)
                    return true;
            }

            return false;
        }

        /// <summary>A HitStopOnly entry is dropped when the character hit it belongs to (same source and sequence) was not applied.</summary>
        private static bool LinkedHitBlocked(ref WorldState world, int count, in PendingHit effect)
        {
            for (int j = 0; j < count; j++)
            {
                ref PendingHit o = ref world.PendingAt(j);
                if (o.Kind == PendingHitKind.HitStopOnly || o.Kind == PendingHitKind.Effect) continue;
                if (o.TargetKind != PendingTargetKind.Character) continue;
                if (o.SourceEntityId == effect.SourceEntityId && o.SourceSequence == effect.SourceSequence)
                    return (o.Reserved & Applied) == 0;
            }

            return false;
        }

        // ---------------- impulse helpers ----------------

        private static float CapOf(in ReactionRow row, in CombatTuning ct) =>
            row.MaxExternalSpeed > 0 ? row.MaxExternalSpeed : ct.MaxExternalSpeed;

        /// <summary>Planar part adds to the external channel (clamped); a non-zero vertical part sets VerticalVelocity.</summary>
        private static void AddImpulse(ref CharacterState c, in CombatTuning ct, Vector3 dv, float cap, int ungroundTicks)
        {
            Vector3 planar = c.External.Planar + new Vector3(dv.x, 0f, dv.z);
            float mag = planar.magnitude;
            if (mag > cap && mag > 0f) planar *= cap / mag;
            c.External.Planar = planar;
            if (dv.y != 0f)
            {
                c.Motor.VerticalVelocity = dv.y;
                if (dv.y > 0f && c.Motor.UngroundTicks < ungroundTicks) c.Motor.UngroundTicks = ungroundTicks;
            }
        }

        private static bool TryRow(in CharacterState c, in SimContext ctx, ReactionTier tier, out ReactionRow row)
        {
            row = default;
            if (tier == ReactionTier.None || !ctx.Tables.TryGetArchetypeOf(in c, out CharacterArchetypeRow arch)) return false;
            return ctx.Tables.TryGetReaction(arch.ReactionSetId, tier, out row);
        }

        private static bool InReactionAction(in CharacterState c, in SimContext ctx) =>
            c.Action.ActionId != 0 && ctx.Tables.TryGetAction(c.Action.ActionId, out ActionRow ar) && ar.Has(ActionFlags.ForcedReaction);

        // ---------------- poise ----------------

        private static void RegenPoise(ref CharacterState c, in SimContext ctx)
        {
            ref PoiseState p = ref c.Poise;
            if (p.Current <= 0f || p.Current >= p.Max) return; // a broken poise refills when the reaction ends
            if (p.RegenDelayTicks > 0)
            {
                p.RegenDelayTicks--;
                return;
            }

            if (!ctx.Tables.TryGetArchetypeOf(in c, out CharacterArchetypeRow arch)) return;
            p.Current = Mathf.Min(p.Max, p.Current + arch.PoiseRegenPerTick);
        }

        /// <summary>
        /// A reacting character whose Forced reaction action is over (completed, or cancelled by the Cancel window, e.g. the
        /// dodge-out of a knockdown) leaves the reaction: tier back to None, GotUp after a knockdown, broken poise refills.
        /// </summary>
        private static void EndFinishedReactions(ref WorldState world, in SimContext ctx)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                ReactionTier tier = c.Reaction.Tier;
                if (tier == ReactionTier.None || tier == ReactionTier.Death) continue;
                if (InReactionAction(in c, in ctx)) continue;

                if (tier == ReactionTier.Knockdown)
                {
                    SimEvent gu = SimEvents.Create(ctx.Tick, SimEventType.GotUp, c.EntityId, c.Motor.Position, c.Reaction.ReactionId);
                    SimEvents.Emit(ref world.Events, in gu);
                    c.HitFlags = (byte)(c.HitFlags & ~(byte)CharacterHitFlags.InGetUp);
                }

                c.Reaction.Tier = ReactionTier.None;
                if (c.Poise.Current <= 0f) c.Poise.Current = c.Poise.Max;
            }
        }

        // ---------------- wall / ground impacts ----------------

        private static void ApplyImpacts(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events)
        {
            if (c.Reaction.Tier < ReactionTier.Stagger || !InReactionAction(in c, in ctx)) return;
            if (!TryRow(in c, in ctx, c.Reaction.Tier, out ReactionRow row)) return;
            ref readonly CombatTuning ct = ref ctx.Tables.Tuning.Combat;

            if (c.MotorHits.HitWall != 0 && c.MotorHits.WallImpactSpeed >= row.OnWall.MinSpeed)
            {
                ref readonly ImpactRow imp = ref row.OnWall;
                Vector3 n = c.MotorHits.WallNormal;
                switch (imp.Kind)
                {
                    case ImpactKind.Stop:
                        c.External.Planar = Vector3.zero;
                        break;
                    case ImpactKind.Reflect:
                        c.External.Planar = Vector3.Reflect(c.External.Planar, n) * imp.Coefficient;
                        c.External.Planar.y = 0f;
                        break;
                    case ImpactKind.ForcedAction:
                        c.External.Planar = Vector3.zero;
                        ForcedActions.Start(ref c, in ctx, ref events, imp.ForcedActionId);
                        break;
                }

                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.WallImpact, c.EntityId, c.Motor.Position, c.Action.ActionId, 0, 0, 0, (int)imp.Kind);
                e.ParamF0 = c.MotorHits.WallImpactSpeed;
                SimEvents.Emit(ref events, in e);
            }

            if (c.MotorHits.Landed != 0 && c.MotorHits.LandingSpeed >= row.OnGround.MinSpeed)
            {
                ref readonly ImpactRow imp = ref row.OnGround;
                float speed = c.MotorHits.LandingSpeed;
                switch (imp.Kind)
                {
                    case ImpactKind.Stop:
                        c.External.Planar = Vector3.zero;
                        c.Motor.VerticalVelocity = 0f;
                        break;
                    case ImpactKind.Reflect:
                        c.Motor.VerticalVelocity = speed * imp.Coefficient;
                        if (c.Motor.UngroundTicks < ct.UngroundTicksOnLaunch) c.Motor.UngroundTicks = ct.UngroundTicksOnLaunch;
                        break;
                    case ImpactKind.ForcedAction:
                        c.External.Planar = Vector3.zero;
                        c.Motor.VerticalVelocity = 0f;
                        if (ForcedActions.Start(ref c, in ctx, ref events, imp.ForcedActionId))
                        {
                            c.Reaction.Tier = ReactionTier.Knockdown;
                            c.Reaction.StartTick = ctx.Tick;
                            c.Reaction.ReactionId = (ushort)imp.ForcedActionId;
                            c.HitFlags |= (byte)CharacterHitFlags.InGetUp;
                        }

                        break;
                }

                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.GroundImpact, c.EntityId, c.Motor.Position, c.Action.ActionId, 0, 0, 0, (int)imp.Kind);
                e.ParamF0 = speed;
                SimEvents.Emit(ref events, in e);
            }
        }

        // ---------------- queue sort ----------------

        /// <summary>Stable insertion sort in place by (TargetKind, TargetId, SourceEntityId, SourceSequence).</summary>
        private static void SortQueue(ref WorldState world, int count)
        {
            for (int i = 1; i < count; i++)
            {
                PendingHit key = world.PendingAt(i);
                int j = i - 1;
                while (j >= 0 && Less(in key, in world.PendingAt(j)))
                {
                    world.PendingAt(j + 1) = world.PendingAt(j);
                    j--;
                }

                world.PendingAt(j + 1) = key;
            }
        }

        private static bool Less(in PendingHit a, in PendingHit b)
        {
            if (a.TargetKind != b.TargetKind) return a.TargetKind < b.TargetKind;
            if (a.TargetId != b.TargetId) return a.TargetId < b.TargetId;
            if (a.SourceEntityId != b.SourceEntityId) return a.SourceEntityId < b.SourceEntityId;
            return a.SourceSequence < b.SourceSequence;
        }
    }
}
