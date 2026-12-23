using System;
using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>One keyed hit shape as authored (Design/07). Baked to a <see cref="HitShapeKey"/>.</summary>
    [Serializable]
    public class HitShapeAuthoring
    {
        [Tooltip("Tick relative to the Hitbox window's start (0 = first tick of the window).")]
        [Min(0)] public int tick;
        public HitShapeKind kind = HitShapeKind.Sphere;
        [Tooltip("Character space: x right, y up, z forward, relative to the motor position (feet).")]
        public Vector3 center = new Vector3(0f, 1f, 1f);
        [Tooltip("Sphere: x = radius. Capsule: x = radius, y = half segment length (along local Y). Box: half size.")]
        public Vector3 extents = new Vector3(0.5f, 0.5f, 0.5f);
        [Tooltip("Euler angles (degrees); baked to a quaternion.")]
        public Vector3 eulerAngles;

        public HitShapeAuthoring() { }

        public HitShapeAuthoring(int tick, HitShapeKind kind, Vector3 center, Vector3 extents, Vector3 euler = default)
        {
            this.tick = tick;
            this.kind = kind;
            this.center = center;
            this.extents = extents;
            eulerAngles = euler;
        }
    }

    /// <summary>
    /// A hitbox spec (Design/07): damage, impulse and keyed shapes. Referenced by id from a <c>Hitbox</c> action window's
    /// Param. Baked to a <see cref="HitboxSpecRow"/> + <see cref="PoolKind.HitShapes"/> slice.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Hitbox Spec", fileName = "HitboxSpec")]
    public sealed class HitboxSpecDefinition : IdentifiedDefinition
    {
        [Header("Damage")]
        [Min(0f)] public float damage = 10f;
        [Min(0f)] public float poiseDamage = 10f;
        [Tooltip("Attacker frame: x right, y up, z forward (rotated by the attacker's facing).")]
        public Vector3 impulseLocal = new Vector3(0f, 0f, 4f);
        [Min(0f)] public float energyGain;
        [Tooltip("Hit-stop for attacker and PvE victim, world ticks, before the global multiplier.")]
        [Min(0)] public int hitStopTicks = 4;
        [Tooltip("0 = once per window; > 0 = re-hit every N scaled action ticks.")]
        [Min(0)] public int multiHitIntervalTicks;

        [Header("Reaction")]
        public ReactionTier minReaction = ReactionTier.None;
        [Tooltip("Optional Forced action replacing the reaction table's action for this hit (stable id must be <= 65535).")]
        public ActionDefinition reactionOverride;

        [Header("Flags")]
        public bool radial;
        public bool affectsSelf;
        public bool ignoreArmor;
        public bool unblockable;

        [Header("Shapes")]
        public List<HitShapeAuthoring> shapes = new List<HitShapeAuthoring>();

        public override DefinitionKind Kind => DefinitionKind.HitboxSpec;

        public override void Bake(SimTablesBuilder builder)
        {
            if (shapes == null || shapes.Count == 0) throw new BakeException($"HitboxSpec '{name}': needs at least one shape.");
            if (reactionOverride != null && (reactionOverride.StableId <= 0 || reactionOverride.StableId > ushort.MaxValue))
                throw new BakeException($"HitboxSpec '{name}': reaction override '{reactionOverride.name}' needs a stable id in 1..65535.");

            // Stable sort by tick: keys of one tick stay in authored order.
            var order = new int[shapes.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = shapes[a].tick.CompareTo(shapes[b].tick);
                return c != 0 ? c : a.CompareTo(b);
            });
            var keys = new List<HitShapeKey>(shapes.Count);
            foreach (int i in order)
            {
                HitShapeAuthoring s = shapes[i];
                if (s == null) throw new BakeException($"HitboxSpec '{name}': null shape.");
                keys.Add(new HitShapeKey
                {
                    Tick = (ushort)Mathf.Clamp(s.tick, 0, ushort.MaxValue),
                    Kind = s.kind,
                    Center = s.center,
                    Extents = s.extents,
                    Rotation = Quaternion.Euler(s.eulerAngles),
                });
            }

            HitboxFlags f = HitboxFlags.None;
            if (radial) f |= HitboxFlags.Radial;
            if (affectsSelf) f |= HitboxFlags.AffectsSelf;
            if (ignoreArmor) f |= HitboxFlags.IgnoreArmor;
            if (unblockable) f |= HitboxFlags.Unblockable;

            var row = new HitboxSpecRow
            {
                ShapeCount = keys.Count,
                ShapeStart = builder.AppendPool(PoolKind.HitShapes, keys),
                Damage = damage,
                PoiseDamage = poiseDamage,
                ImpulseLocal = impulseLocal,
                EnergyGain = energyGain,
                HitStopTicks = (ushort)Mathf.Clamp(hitStopTicks, 0, ushort.MaxValue),
                MultiHitIntervalTicks = (ushort)Mathf.Clamp(multiHitIntervalTicks, 0, ushort.MaxValue),
                ReactionOverrideId = reactionOverride != null ? (ushort)reactionOverride.StableId : (ushort)0,
                MinReaction = minReaction,
                Flags = f,
            };
            builder.AddRow(DefinitionKind.HitboxSpec, StableId, row);
        }
    }
}
