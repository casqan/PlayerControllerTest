using System;
using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>One combo-graph transition as authored (Design/05). Baked to a <see cref="TransitionRow"/>.</summary>
    [Serializable]
    public class TransitionAuthoring
    {
        public ActionDefinition target;
        public AuthoringButton button = AuthoringButton.LightAttack;
        public IntentType intent = IntentType.Press;
        [Tooltip("Hold: threshold in world ticks (0 = tuning default).")]
        [Min(0)] public int holdTicks;
        public TransitionDirection direction = TransitionDirection.Any;
        public GroundCondition ground = GroundCondition.Any;
        [Tooltip("Inclusive scaled-action-tick range of the current action; -1 = unbounded.")]
        public int timingStart = -1;
        public int timingEnd = -1;
        public CharacterFlagMask requiredFlags;
        public CharacterFlagMask forbiddenFlags;
        public AuthoringButtonMask heldButtons;
        public AuthoringButtonMask notHeldButtons;
        [Tooltip("Combo memory condition (M4); may be empty.")]
        public ActionDefinition comboMemory;
        public ResourceKind requirementResource;
        public float requirementAmount;
    }

    /// <summary>Ordered transitions out of one action.</summary>
    [Serializable]
    public class ActionTransitions
    {
        public ActionDefinition from;
        public List<TransitionAuthoring> transitions = new List<TransitionAuthoring>();
    }

    /// <summary>A moveset (Design/05): entry table + per-action transition lists. Baked to a <see cref="MovesetRow"/>.</summary>
    [CreateAssetMenu(menuName = "Game/Character/Moveset", fileName = "Moveset")]
    public sealed class MovesetDefinition : IdentifiedDefinition
    {
        [Tooltip("Actions that belong to this moveset (informational / tooling; transitions define behaviour).")]
        public List<ActionDefinition> actions = new List<ActionDefinition>();
        [Tooltip("Ordered entry table: used when no action is running, and as fallback.")]
        public List<TransitionAuthoring> entryTransitions = new List<TransitionAuthoring>();
        public List<ActionTransitions> actionTransitions = new List<ActionTransitions>();

        public override DefinitionKind Kind => DefinitionKind.Moveset;

        public override void Bake(SimTablesBuilder builder)
        {
            var row = new MovesetRow();
            var entry = BakeTransitions(entryTransitions, "entry table");
            row.EntryCount = entry.Count;
            row.EntryStart = entry.Count > 0 ? builder.AppendPool(PoolKind.Transitions, entry) : 0;

            var seen = new HashSet<int>();
            var froms = new List<ActionTransitions>();
            foreach (ActionTransitions at in actionTransitions)
            {
                if (at == null || at.from == null) throw new BakeException($"Moveset '{name}': a transition list has no 'from' action.");
                if (at.from.StableId <= 0) throw new BakeException($"Moveset '{name}': 'from' action '{at.from.name}' has no stable id.");
                if (!seen.Add(at.from.StableId))
                    throw new BakeException($"Moveset '{name}': duplicate 'from' action '{at.from.name}'.");
                froms.Add(at);
            }

            froms.Sort((a, b) => a.from.StableId.CompareTo(b.from.StableId));
            var maRows = new List<MovesetActionRow>(froms.Count);
            foreach (ActionTransitions at in froms)
            {
                var list = BakeTransitions(at.transitions, $"action '{at.from.name}'");
                maRows.Add(new MovesetActionRow
                {
                    ActionId = at.from.StableId,
                    TransitionCount = list.Count,
                    TransitionStart = list.Count > 0 ? builder.AppendPool(PoolKind.Transitions, list) : 0,
                });
            }

            row.ActionsCount = maRows.Count;
            row.ActionsStart = maRows.Count > 0 ? builder.AppendPool(PoolKind.MovesetActions, maRows) : 0;
            builder.AddRow(DefinitionKind.Moveset, StableId, row);
        }

        private List<TransitionRow> BakeTransitions(List<TransitionAuthoring> src, string where)
        {
            var result = new List<TransitionRow>(src?.Count ?? 0);
            if (src == null) return result;
            for (int i = 0; i < src.Count; i++)
            {
                TransitionAuthoring t = src[i];
                string at = $"Moveset '{name}' {where} transition {i}";
                if (t == null) throw new BakeException($"{at}: null entry.");
                if (t.target == null) throw new BakeException($"{at}: no target action.");
                if (t.target.StableId <= 0) throw new BakeException($"{at}: target '{t.target.name}' has no stable id (unregistered).");
                if (t.comboMemory != null && t.comboMemory.StableId <= 0)
                    throw new BakeException($"{at}: combo memory action '{t.comboMemory.name}' has no stable id.");
                result.Add(new TransitionRow
                {
                    TargetActionId = t.target.StableId,
                    Button = (uint)t.button,
                    Intent = t.intent,
                    Direction = t.direction,
                    Ground = t.ground,
                    RequirementResource = t.requirementResource,
                    HoldTicks = (ushort)Mathf.Clamp(t.holdTicks, 0, ushort.MaxValue),
                    TimingStart = (short)Mathf.Clamp(t.timingStart, -1, short.MaxValue),
                    TimingEnd = (short)Mathf.Clamp(t.timingEnd, -1, short.MaxValue),
                    RequiredFlags = (uint)t.requiredFlags,
                    ForbiddenFlags = (uint)t.forbiddenFlags,
                    HeldMask = (uint)t.heldButtons,
                    NotHeldMask = (uint)t.notHeldButtons,
                    ComboMemoryActionId = t.comboMemory != null ? t.comboMemory.StableId : 0,
                    RequirementAmount = t.requirementAmount,
                });
            }

            return result;
        }
    }
}
