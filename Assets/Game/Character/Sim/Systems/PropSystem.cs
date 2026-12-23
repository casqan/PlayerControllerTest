using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Sim props (barrels; Design/06, M3 plan "Sim props"). Health damage is applied in phase 13 from Prop-target queue
    /// entries; health &lt;= 0 arms a detonation one tick later (phase 11 of the next tick), so chain reactions step one tick
    /// per hop. Detonation emits <see cref="SimEventType.PropDetonated"/> and radial <see cref="PendingHit"/>s (characters
    /// in id order, then other props in id order) that the Reactions phase applies like any hit.
    /// </summary>
    public static class PropSystem
    {
        /// <summary>Copy of a prop from a readonly world (KCC collider sync, presentation, tests). Id 1-based; default if out of range.</summary>
        public static unsafe PropState Read(in WorldState world, int propId)
        {
            int slot = propId - 1;
            if ((uint)slot >= PropArray.Capacity) return default;
            fixed (byte* p = world.Props.Bytes)
                return *(PropState*)(p + slot * PropState.Size);
        }

        /// <summary>Phase 11, after hit detection: props whose DetonateTick has arrived explode (events + radial PendingHits, chain per hop).</summary>
        public static void RunDetonations(ref WorldState world, in SimContext ctx)
        {
            for (int slot = 0; slot < PropArray.Capacity; slot++)
            {
                ref PropState p = ref world.PropAtSlot(slot);
                if (p.Active == 0) continue;
                if ((p.Flags & (byte)PropStateFlags.Detonating) == 0 || (p.Flags & (byte)PropStateFlags.Destroyed) != 0) continue;
                if (p.DetonateTick > world.Tick) continue;
                Detonate(ref world, in ctx, slot);
            }
        }

        /// <summary>Phase 13, after <see cref="ReactionSystem.Run"/>: apply Prop-target queue entries (damage, Detonating); clear destroyed props.</summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            // Props that detonated on an earlier tick leave the world now (presenters read the event position).
            for (int slot = 0; slot < PropArray.Capacity; slot++)
            {
                ref PropState p = ref world.PropAtSlot(slot);
                if (p.Active != 0 && (p.Flags & (byte)PropStateFlags.Destroyed) != 0 && p.DetonateTick < world.Tick)
                    p = default;
            }

            int count = world.Pending.Count;
            for (int i = 0; i < count; i++)
            {
                PendingHit hit = world.PendingAt(i);
                if (hit.TargetKind != PendingTargetKind.Prop) continue;
                if (hit.Kind == PendingHitKind.Effect || hit.Kind == PendingHitKind.HitStopOnly) continue;
                if ((uint)(hit.TargetId - 1) >= PropArray.Capacity) continue;

                ref PropState p = ref world.Prop(hit.TargetId);
                if (p.Active == 0) continue;
                if ((p.Flags & (byte)(PropStateFlags.Detonating | PropStateFlags.Destroyed)) != 0) continue;
                if (!(hit.Damage > 0f)) continue;

                p.Health -= hit.Damage;
                if (hit.SourceEntityId != 0) p.OwnerEntityId = hit.SourceEntityId;
                SimEvent e = SimEvents.Create(world.Tick, SimEventType.PropDamaged, -p.PropId, p.Position, hit.SourceActionId,
                    0, hit.SourceSequence, 0, hit.SourceEntityId);
                e.ParamF0 = hit.Damage;
                SimEvents.Emit(ref world.Events, in e);

                if (p.Health <= 0f)
                {
                    p.Flags |= (byte)PropStateFlags.Detonating;
                    p.DetonateTick = world.Tick + 1;
                }
            }
        }

        private static void Detonate(ref WorldState world, in SimContext ctx, int slot)
        {
            PropState self = world.PropAtSlot(slot);
            {
                ref PropState p = ref world.PropAtSlot(slot);
                p.Flags |= (byte)PropStateFlags.Destroyed;
                p.Flags = (byte)(p.Flags & ~(byte)PropStateFlags.Detonating);
                p.DetonateTick = world.Tick; // the slot is cleared by Run on a later tick
            }

            if (!ctx.Tables.TryGetPropDef(self.DefinitionId, out PropDefRow def)) return;
            float radius = def.ExplosionRadius;
            Vector3 center = self.Position + Vector3.up * (def.BodyHeight * 0.5f);

            SimEvent ev = SimEvents.Create(world.Tick, SimEventType.PropDetonated, -self.PropId, self.Position, 0, 0, 0, 0,
                self.OwnerEntityId);
            ev.ParamF0 = radius;
            SimEvents.Emit(ref world.Events, in ev);
            if (!(radius > 0f)) return;

            ISimWorldQuery query = ctx.Motor as ISimWorldQuery;
            bool needsLos = def.Has(PropDefFlags.ExplosionNeedsLineOfSight) && query != null;
            float bodyHeight = ctx.Tables.Tuning.Combat.BodyCapsuleHeight;
            int ordinal = 0;

            for (int s = 0; s < CharacterArray.Capacity; s++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(s);
                if (c.Active == 0 || c.HasFlag(CharacterFlags.Dead)) continue;
                Vector3 target = c.Motor.Position + Vector3.up * (bodyHeight * 0.5f);
                if (!TryFalloff(center, target, radius, def.Falloff, needsLos, query, out float f, out Vector3 dir)) continue;

                Vector3 planar = new Vector3(dir.x, 0f, dir.z);
                planar = planar.sqrMagnitude > 1e-8f ? planar.normalized : Vector3.forward;
                PendingHit hit = Make(in self, in def, ordinal++, c.EntityId, PendingTargetKind.Character, f, radius, center);
                hit.Impulse = planar * (def.ExplosionImpulse.x * f) + Vector3.up * (def.ExplosionImpulse.y * f);
                hit.HitStopTicks = def.HitStopTicks;
                WorldStateOps.PushPending(ref world, in hit);
            }

            for (int s = 0; s < PropArray.Capacity; s++)
            {
                if (s == slot) continue;
                ref PropState o = ref world.PropAtSlot(s);
                if (o.Active == 0 || (o.Flags & (byte)(PropStateFlags.Detonating | PropStateFlags.Destroyed)) != 0) continue;
                float oh = ctx.Tables.TryGetPropDef(o.DefinitionId, out PropDefRow od) ? od.BodyHeight : 0f;
                Vector3 target = o.Position + Vector3.up * (oh * 0.5f);
                if (!TryFalloff(center, target, radius, def.Falloff, needsLos, query, out float f, out _)) continue;
                PendingHit hit = Make(in self, in def, ordinal++, o.PropId, PendingTargetKind.Prop, f, radius, center);
                WorldStateOps.PushPending(ref world, in hit);
            }
        }

        private static bool TryFalloff(Vector3 center, Vector3 target, float radius, float falloff, bool needsLos,
            ISimWorldQuery query, out float factor, out Vector3 dir)
        {
            dir = target - center;
            float d = dir.magnitude;
            factor = 0f;
            if (d >= radius) return false;
            factor = falloff > 0f ? Mathf.Pow(1f - d / radius, falloff) : 1f;
            if (!(factor > 0f)) return false;
            if (needsLos && !query.LineOfSight(center, target)) return false;
            return true;
        }

        private static PendingHit Make(in PropState src, in PropDefRow def, int ordinal, int targetId, PendingTargetKind kind,
            float factor, float radius, Vector3 origin) => new PendingHit
        {
            TargetId = targetId,
            TargetKind = kind,
            SourceEntityId = src.OwnerEntityId,
            SourceSequence = src.PropId * 256 + ordinal,
            Origin = origin,
            Damage = def.ExplosionDamage * factor,
            PoiseDamage = def.ExplosionPoise * factor,
            Kind = PendingHitKind.Explosion,
            Flags = (byte)(PendingHitFlags.Radial | PendingHitFlags.AffectsSelf),
            Radius = radius,
        };
    }
}
