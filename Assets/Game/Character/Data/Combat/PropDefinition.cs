using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>A sim prop (barrel; Design/01, 06): health, body capsule and explosion data. Baked to a <see cref="PropDefRow"/>.</summary>
    [CreateAssetMenu(menuName = "Game/Character/Prop", fileName = "Prop")]
    public sealed class PropDefinition : IdentifiedDefinition<PropDefRow>
    {
        [Min(1f)] public float maxHealth = 30f;

        [Header("Body (hit detection capsule, base at the prop position)")]
        [Min(0.01f)] public float bodyRadius = 0.4f;
        [Min(0.02f)] public float bodyHeight = 1f;

        [Header("Explosion")]
        [Min(0f)] public float explosionRadius = 4f;
        [Min(0f)] public float explosionDamage = 40f;
        [Min(0f)] public float explosionPoise = 60f;
        [Tooltip("Falloff exponent: factor = (1 - d / radius) ^ falloff.")]
        [Min(0f)] public float falloff = 1f;
        [Tooltip("x = radial impulse magnitude, y = extra vertical impulse (scaled by falloff). z unused.")]
        public Vector3 explosionImpulse = new Vector3(14f, 6f, 0f);
        [Min(0)] public int hitStopTicks = 6;
        public bool explosionNeedsLineOfSight = true;
        [Tooltip("0 = none; 1 = solid for KCC (SimProp layer).")]
        [Range(0, 255)] public int collisionKind = 1;

        public override DefinitionKind Kind => DefinitionKind.Prop;

        protected override PropDefRow BakeRow() => new PropDefRow
        {
            MaxHealth = maxHealth,
            ExplosionRadius = explosionRadius,
            ExplosionDamage = explosionDamage,
            ExplosionPoise = explosionPoise,
            Falloff = falloff,
            ExplosionImpulse = explosionImpulse,
            HitStopTicks = (ushort)Mathf.Clamp(hitStopTicks, 0, ushort.MaxValue),
            CollisionKind = (byte)Mathf.Clamp(collisionKind, 0, 255),
            Flags = explosionNeedsLineOfSight ? PropDefFlags.ExplosionNeedsLineOfSight : PropDefFlags.None,
            BodyRadius = bodyRadius,
            BodyHeight = bodyHeight,
        };
    }
}
