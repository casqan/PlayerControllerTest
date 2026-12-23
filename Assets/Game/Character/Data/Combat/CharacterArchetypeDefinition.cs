using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>Authoring mirror of <see cref="ArchetypeFlags"/>.</summary>
    [System.Flags]
    public enum ArchetypeFlagMask
    {
        None = 0,
        PlayerControlled = 1 << 0,
        Dummy = 1 << 1,
    }

    /// <summary>
    /// Static per-character combat stats (Design/06, 10): mass, resource maxima and regen, reaction thresholds and the
    /// reaction set. Baked to a <see cref="CharacterArchetypeRow"/>. Mass is fixed per archetype in M3.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Archetype", fileName = "Archetype")]
    public sealed class CharacterArchetypeDefinition : IdentifiedDefinition<CharacterArchetypeRow>
    {
        public ArchetypeFlagMask flags = ArchetypeFlagMask.PlayerControlled;
        [Min(0.01f)] public float mass = 70f;
        [Range(0, 3)] [Tooltip("Light, Medium, Heavy, Boss: soft-separation mobility.")]
        public int massClass = 1;

        [Header("Health")]
        [Min(1f)] public float maxHealth = 100f;
        [Min(0f)] public float healthRegenPerTick;

        [Header("Poise")]
        [Min(0f)] public float maxPoise = 30f;
        [Min(0f)] public float poiseRegenPerTick = 0.5f;
        [Min(0)] public int poiseRegenDelayTicks = 90;

        [Header("Stamina / Energy")]
        [Min(0f)] public float staminaMax = 100f;
        [Min(0f)] public float staminaRegenPerTick = 0.8f;
        [Min(0)] public int staminaRegenDelayTicks = 30;
        [Min(0f)] public float energyMax = 100f;

        [Header("Reaction")]
        [Tooltip("|impulse| / mass thresholds: below Knockback = Stagger, below Launch = Knockback, else Launch.")]
        [Min(0f)] public float knockbackImpulse = 0.05f;
        [Min(0f)] public float launchImpulse = 0.12f;
        public ReactionSetDefinition reactionSet;

        public override DefinitionKind Kind => DefinitionKind.Archetype;

        protected override CharacterArchetypeRow BakeRow()
        {
            if (StableId > ushort.MaxValue)
                throw new BakeException($"Archetype '{name}': stable id {StableId} must be <= 65535 (stored in CharacterState.ArchetypeId).");
            if (reactionSet != null && reactionSet.StableId <= 0)
                throw new BakeException($"Archetype '{name}': reaction set '{reactionSet.name}' has no stable id.");
            return new CharacterArchetypeRow
            {
                Mass = mass,
                MaxHealth = maxHealth,
                MaxPoise = maxPoise,
                PoiseRegenPerTick = poiseRegenPerTick,
                StaminaMax = staminaMax,
                StaminaRegenPerTick = staminaRegenPerTick,
                EnergyMax = energyMax,
                HealthRegenPerTick = healthRegenPerTick,
                KnockbackImpulse = knockbackImpulse,
                LaunchImpulse = launchImpulse,
                ReactionSetId = reactionSet != null ? reactionSet.StableId : 0,
                PoiseRegenDelayTicks = (ushort)Mathf.Clamp(poiseRegenDelayTicks, 0, ushort.MaxValue),
                StaminaRegenDelayTicks = (ushort)Mathf.Clamp(staminaRegenDelayTicks, 0, ushort.MaxValue),
                MassClass = (byte)Mathf.Clamp(massClass, 0, 3),
                Flags = (ArchetypeFlags)(uint)flags,
            };
        }
    }
}
