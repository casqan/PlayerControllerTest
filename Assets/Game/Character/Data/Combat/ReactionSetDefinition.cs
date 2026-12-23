using System;
using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>Authored impact handling (wall / ground). Baked to an <see cref="ImpactRow"/>.</summary>
    [Serializable]
    public class ImpactAuthoring
    {
        public ImpactKind kind = ImpactKind.Stop;
        [Min(0f)] public float coefficient = 0.5f;
        [Tooltip("ForcedAction: the Forced action to start (wall splat, knockdown).")]
        public ActionDefinition forcedAction;
        [Tooltip("Minimum impact speed (m/s).")]
        [Min(0f)] public float minSpeed = 4f;
    }

    /// <summary>One tier of a reaction set as authored. Baked to a <see cref="ReactionRow"/>.</summary>
    [Serializable]
    public class ReactionAuthoring
    {
        public ReactionTier tier = ReactionTier.Stagger;
        [Tooltip("Forced action started for this tier (empty for Flinch).")]
        public ActionDefinition forcedAction;
        [Min(0f)] public float impulseMultiplier = 1f;
        [Tooltip("Gravity scale while the reaction runs (juggle, e.g. 0.6); 1 = unchanged.")]
        [Min(0f)] public float gravityScale = 1f;
        [Tooltip("m/s; 0 = CombatTuning.MaxExternalSpeed.")]
        [Min(0)] public int maxExternalSpeed;
        public ImpactAuthoring onWall = new ImpactAuthoring();
        public ImpactAuthoring onGround = new ImpactAuthoring { minSpeed = 0f };
        public CancelCategoryMask airRecoveryCancelMask;
    }

    /// <summary>
    /// A reaction set (Design/06): one row per <see cref="ReactionTier"/>, so armor / dummy / boss archetypes can react
    /// differently. Baked to a <see cref="ReactionSetRow"/> + <see cref="PoolKind.ReactionRows"/> slice sorted by tier.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Reaction Set", fileName = "ReactionSet")]
    public sealed class ReactionSetDefinition : IdentifiedDefinition
    {
        public List<ReactionAuthoring> reactions = new List<ReactionAuthoring>();

        public override DefinitionKind Kind => DefinitionKind.ReactionSet;

        public override void Bake(SimTablesBuilder builder)
        {
            var list = new List<ReactionRow>(reactions.Count);
            var seen = new HashSet<ReactionTier>();
            foreach (ReactionAuthoring r in reactions)
            {
                if (r == null) throw new BakeException($"ReactionSet '{name}': null reaction.");
                if (r.tier == ReactionTier.None) throw new BakeException($"ReactionSet '{name}': tier None has no reaction row.");
                if (!seen.Add(r.tier)) throw new BakeException($"ReactionSet '{name}': duplicate tier {r.tier}.");
                list.Add(new ReactionRow
                {
                    Tier = r.tier,
                    MaxExternalSpeed = (ushort)Mathf.Clamp(r.maxExternalSpeed, 0, ushort.MaxValue),
                    ForcedActionId = IdOf(r.forcedAction, $"{r.tier} forced action"),
                    ImpulseMultiplier = r.impulseMultiplier,
                    GravityScale = r.gravityScale,
                    OnWall = BakeImpact(r.onWall, $"{r.tier} wall"),
                    OnGround = BakeImpact(r.onGround, $"{r.tier} ground"),
                    AirRecoveryCancelMask = (ushort)(int)r.airRecoveryCancelMask,
                });
            }

            list.Sort((a, b) => ((int)a.Tier).CompareTo((int)b.Tier));
            builder.AddRow(DefinitionKind.ReactionSet, StableId, new ReactionSetRow
            {
                RowCount = list.Count,
                RowStart = list.Count > 0 ? builder.AppendPool(PoolKind.ReactionRows, list) : 0,
            });
        }

        private ImpactRow BakeImpact(ImpactAuthoring i, string where)
        {
            if (i == null) return default;
            return new ImpactRow
            {
                Kind = i.kind,
                Coefficient = i.coefficient,
                ForcedActionId = IdOf(i.forcedAction, where),
                MinSpeed = i.minSpeed,
            };
        }

        private int IdOf(ActionDefinition a, string where)
        {
            if (a == null) return 0;
            if (a.StableId <= 0) throw new BakeException($"ReactionSet '{name}' {where}: action '{a.name}' has no stable id.");
            return a.StableId;
        }
    }
}
