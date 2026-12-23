using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    public enum ValidationSeverity { Info = 0, Warning = 1, Error = 2 }

    public readonly struct ValidationIssue
    {
        public readonly ValidationSeverity Severity;
        public readonly string Message;
        public readonly string Location;

        public ValidationIssue(ValidationSeverity severity, string message, string location)
        {
            Severity = severity;
            Message = message;
            Location = location;
        }

        public override string ToString() => $"[{Severity}] {Location}: {Message}";
    }

    /// <summary>Pure authoring-time checks for <see cref="MovesetDefinition"/> (Design/05 Rules, Design/14).</summary>
    public static class MovesetValidator
    {
        public static List<ValidationIssue> Validate(MovesetDefinition m)
        {
            var issues = new List<ValidationIssue>();
            if (m == null) return issues;

            var inList = new HashSet<ActionDefinition>(m.actions ?? new List<ActionDefinition>());
            var graph = new Dictionary<ActionDefinition, List<TransitionAuthoring>>();

            CheckList(m.entryTransitions, "Entry table", inList, issues);
            if (m.actionTransitions != null)
            {
                foreach (ActionTransitions at in m.actionTransitions)
                {
                    if (at == null) continue;
                    string loc = $"From '{(at.from != null ? at.from.name : "<null>")}'";
                    if (at.from == null)
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "Transition list has no 'from' action.", loc));
                        continue;
                    }
                    if (!inList.Contains(at.from))
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, "'from' action is not in the moveset's action list.", loc));
                    if (graph.ContainsKey(at.from))
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "Duplicate 'from' action.", loc));
                    else
                        graph[at.from] = at.transitions;
                    CheckList(at.transitions, loc, inList, issues);
                }
            }

            // Reachability from the entry table.
            var reached = new HashSet<ActionDefinition>();
            var stack = new Stack<ActionDefinition>();
            void Visit(List<TransitionAuthoring> list)
            {
                if (list == null) return;
                foreach (TransitionAuthoring t in list)
                    if (t != null && t.target != null && reached.Add(t.target)) stack.Push(t.target);
            }
            Visit(m.entryTransitions);
            while (stack.Count > 0)
                if (graph.TryGetValue(stack.Pop(), out var next)) Visit(next);
            foreach (ActionDefinition a in inList)
                if (a != null && !reached.Contains(a))
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "Action is unreachable from the entry table.", $"Action '{a.name}'"));
            return issues;
        }

        private static void CheckList(List<TransitionAuthoring> list, string loc, HashSet<ActionDefinition> inList, List<ValidationIssue> issues)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                TransitionAuthoring t = list[i];
                string where = $"{loc} #{i}";
                if (t == null)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "Null transition.", where));
                    continue;
                }
                if (t.target == null)
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "Transition has no target action.", where));
                else if (!inList.Contains(t.target))
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"Target '{t.target.name}' is not in the moveset's action list.", where));

                for (int j = 0; j < i; j++)
                {
                    TransitionAuthoring e = list[j];
                    if (e == null || !Shadows(e, t)) continue;
                    if (Shadows(t, e) && e.target == t.target)
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"Duplicate of transition #{j} (identical conditions and target).", where));
                    else
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"Shadowed by earlier transition #{j}: it matches every intent this one does, so this never fires.", where));
                    break;
                }
            }
        }

        /// <summary>True when <paramref name="e"/> (earlier) matches every situation that <paramref name="l"/> (later) matches.</summary>
        public static bool Shadows(TransitionAuthoring e, TransitionAuthoring l)
        {
            if (e.button != l.button) return false;
            bool intentOk = e.intent == l.intent
                ? (e.intent != IntentType.Hold || e.holdTicks == l.holdTicks)
                : e.intent == IntentType.Press && l.intent == IntentType.Tap;
            if (!intentOk) return false;
            if (!DirectionCovers(e.direction, l.direction)) return false;
            if (e.ground != GroundCondition.Any && e.ground != l.ground) return false;
            if (e.timingStart >= 0 && (l.timingStart < 0 || e.timingStart > l.timingStart)) return false;
            if (e.timingEnd >= 0 && (l.timingEnd < 0 || e.timingEnd < l.timingEnd)) return false;
            if ((e.requiredFlags & ~l.requiredFlags) != 0) return false;
            if ((e.forbiddenFlags & ~l.forbiddenFlags) != 0) return false;
            if ((e.heldButtons & ~l.heldButtons) != 0) return false;
            if ((e.notHeldButtons & ~l.notHeldButtons) != 0) return false;
            bool eReq = e.requirementResource != ResourceKind.None && e.requirementAmount > 0f;
            if (eReq && !(e.requirementResource == l.requirementResource && Mathf.Approximately(e.requirementAmount, l.requirementAmount)))
                return false;
            if (e.comboMemory != null && e.comboMemory != l.comboMemory) return false;
            return true;
        }

        private static bool DirectionCovers(TransitionDirection e, TransitionDirection l)
        {
            if (e == TransitionDirection.Any || e == l) return true;
            if (e == TransitionDirection.AnyDirectional)
                return l == TransitionDirection.Forward || l == TransitionDirection.Back || l == TransitionDirection.Left || l == TransitionDirection.Right;
            return false;
        }
    }

    /// <summary>Pure authoring-time checks for <see cref="ActionDefinition"/>.</summary>
    public static class ActionValidator
    {
        public static List<ValidationIssue> Validate(ActionDefinition a)
        {
            var issues = new List<ValidationIssue>();
            if (a == null) return issues;
            string name = a.name;

            if (a.Clip == null)
                issues.Add(new ValidationIssue(ValidationSeverity.Info, "No animation clip assigned.", $"Action '{name}'"));
            if (a.motionKind == ActionMotionKind.CodeCurve && Mathf.Approximately(a.motionDistance, 0f) && Mathf.Approximately(a.motionYawDegrees, 0f))
                issues.Add(new ValidationIssue(ValidationSeverity.Warning, "Code-curve motion has zero distance and yaw.", $"Action '{name}'"));
            if (a.motionKind == ActionMotionKind.BakedRootMotion && a.motionAsset == null)
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "BakedRootMotion needs a motion asset.", $"Action '{name}'"));

            var ws = a.windows;
            if (ws == null) return issues;
            for (int i = 0; i < ws.Count; i++)
            {
                ActionWindowAuthoring w = ws[i];
                string loc = $"Window #{i} ({w?.type})";
                if (w == null) { issues.Add(new ValidationIssue(ValidationSeverity.Error, "Null window.", loc)); continue; }
                if (w.type == ActionWindowType.None)
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "Window type is None.", loc));
                if (w.start > w.end)
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, $"Start {w.start} is after end {w.end}.", loc));
                if (w.end > a.lengthTicks || w.start > a.lengthTicks)
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"Window extends beyond action length ({a.lengthTicks} ticks).", loc));
                bool instant = w.type == ActionWindowType.Event || w.type == ActionWindowType.SpawnProjectile;
                if (!instant && w.start <= w.end && w.end - w.start + 1 < 2)
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "Window is shorter than 2 ticks.", loc));

                if (!ConflictsOnOverlap(w.type)) continue;
                for (int j = 0; j < i; j++)
                {
                    ActionWindowAuthoring o = ws[j];
                    if (o == null || o.type != w.type) continue;
                    if (w.start <= o.end && o.start <= w.end)
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"Overlaps window #{j} of the same type.", loc));
                }
            }
            return issues;
        }

        private static bool ConflictsOnOverlap(ActionWindowType t) =>
            t == ActionWindowType.Startup || t == ActionWindowType.Active || t == ActionWindowType.Recovery ||
            t == ActionWindowType.Tracking || t == ActionWindowType.Locomotion || t == ActionWindowType.SuperArmor;
    }
}
